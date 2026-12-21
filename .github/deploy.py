import ftplib
import base64
import xml.etree.ElementTree as ET
import io
import hashlib
import json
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
            return operation(ftp)
        except ftplib.all_errors as error:
            if ftp:
                ftp.close()
            ftp = None
            print(f"{label}: {type(error).__name__} {str(error)[:100]}", flush=True)
            if attempt == 3 or str(error).startswith("530"):
                raise
            time.sleep(3 * (attempt + 1))


def upload(client, path):
    with path.open("rb") as stream:
        command = "STOR " + path.as_posix()
        try:
            client.storbinary(command, stream, blocksize=65536)
        except ftplib.error_perm as error:
            if not str(error).startswith("550") or not path.parent.parts:
                raise
            for directory in reversed(path.parents):
                if directory.parts:
                    try:
                        client.mkd(directory.as_posix())
                    except ftplib.error_perm as mkdir_error:
                        if not str(mkdir_error).startswith("550"):
                            raise
            stream.seek(0)
            client.storbinary(command, stream, blocksize=65536)


manifest = "whitehatone-deploy-v1.manifest"


def previous_files(client):
    data = io.BytesIO()
    try:
        client.retrbinary("RETR " + manifest, data.write)
    except ftplib.error_perm as error:
        if str(error).startswith("550"):
            return {}
        raise
    try:
        result = json.loads(data.getvalue())
        return result if isinstance(result, dict) else {}
    except (ValueError, UnicodeError):
        return {}


def save_manifest(client, files):
    client.storbinary("STOR " + manifest, io.BytesIO(json.dumps(files).encode()))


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
# Never include production configuration or its digest in the file list.
files = {p.as_posix(): hashlib.sha256(p.read_bytes()).hexdigest()
         for p in sorted(Path(".").rglob("*")) if p.is_file() and p != Path("web.config")}
previous = {} if os.getenv("FULL_UPLOAD") == "true" else transfer("Read manifest", previous_files)
changed = [Path(name) for name, digest in files.items() if previous.get(name) != digest]
print(f"Uploading {len(changed)} changed files and web.config, skipping {len(files)-len(changed)} unchanged files.")
# Invalidate the baseline before overwriting anything so a failed run cannot hide partial changes.
transfer("Reset manifest", lambda c: save_manifest(c, {}))
try:
    transfer("Maintenance", lambda c: c.storbinary("STOR app_offline.htm", io.BytesIO(b"Deployment in progress")))
    time.sleep(5)
    for file in changed + [Path("web.config")]:
        print(f"Uploading {file}", flush=True)
        transfer(file, lambda c: upload(c, file))
    transfer("Save manifest", lambda c: save_manifest(c, files))
finally:
    transfer("Resume site", lambda c: c.delete("app_offline.htm"))
    ftp.close()
