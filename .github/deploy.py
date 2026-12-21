import ftplib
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
