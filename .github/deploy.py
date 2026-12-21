import ftplib
import base64
import xml.etree.ElementTree as ET
import io
import os
import ssl
import time
from pathlib import Path

ftp = None


def transfer(label, operation):
    global ftp
    for attempt in range(4):
        try:
            if ftp is None:
                ftp = ftplib.FTP_TLS(context=ssl.create_default_context(), timeout=40)
                ftp.connect("site120119.siteasp.net", 21)
                ftp.login("site120119", os.environ["FTP_PASSWORD"])
                ftp.prot_p()
            ftp.cwd("/wwwroot")
            operation(ftp)
            return
        except ftplib.all_errors as error:
            if ftp:
                ftp.close()
            ftp = None
            print(f"{label}: {type(error).__name__} {str(error)[:100]}", flush=True)
            if attempt == 3 or str(error).startswith("530"):
                raise
            time.sleep(3 * (attempt + 1))


def upload(client, path):
    for directory in path.parent.parts:
        try:
            client.cwd(directory)
        except ftplib.error_perm:
            client.mkd(directory)
            client.cwd(directory)
    with path.open("rb") as stream:
        client.storbinary("STOR " + path.name, stream, blocksize=65536)


os.chdir("publish")
assert Path("web.config").is_file()
password = os.getenv("DB_PASSWORD")
key = os.getenv("JWT_KEY")
invite = os.getenv("INVITE")
if password and key:
    if len(base64.b64decode(key, validate=True)) < 32:
        raise ValueError("JWT_KEY must contain at least 32 random bytes encoded as Base64")
    if invite and len(invite) < 32:
        raise ValueError("REGISTRATION_INVITE must have at least 32 characters")
    # Only the deployment runner's temporary copy contains production configuration.
    config = ET.parse("web.config")
    variables = ET.SubElement(config.find(".//aspNetCore"), "environmentVariables")
    for name, value in [("Database__Password", password), ("Jwt__Key", key), ("Registration__Invite", invite)]:
        if value:
            ET.SubElement(variables, "environmentVariable", name=name, value=value)
    config.write("web.config", encoding="utf-8", xml_declaration=True)
else:
    print("::warning::Auth disabled until MONSTERASP_DB_PASSWORD and JWT_KEY are configured.")
transfer("Maintenance", lambda c: c.storbinary("STOR app_offline.htm", io.BytesIO(b"Deployment in progress")))
try:
    time.sleep(5)
    for file in sorted(Path(".").rglob("*")):
        if file.is_file():
            print(f"Uploading {file}", flush=True)
            transfer(file, lambda c: upload(c, file))
finally:
    transfer("Resume site", lambda c: c.delete("app_offline.htm"))
    ftp.close()
