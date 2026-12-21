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
admin_email = os.getenv("ADMIN_EMAIL")
admin_password = os.getenv("ADMIN_PASSWORD")
if admin_email or admin_password:
    if not all([admin_email, admin_password, password, key]):
        raise ValueError("SuperAdmin requires both seed secrets and configured database and JWT credentials")
if password and key:
    if len(base64.b64decode(key, validate=True)) < 32:
        raise ValueError("JWT_KEY must contain at least 32 random bytes encoded as Base64")
    if invite and len(invite) < 32:
        raise ValueError("REGISTRATION_INVITE must have at least 32 characters")
    # Only the deployment runner's temporary copy contains production configuration.
    config = ET.parse("web.config")
    variables = ET.SubElement(config.find(".//aspNetCore"), "environmentVariables")
    for name, value in [("Database__Password", password), ("Jwt__Key", key), ("Registration__Invite", invite),
                        ("SuperAdmin__Email", admin_email), ("SuperAdmin__Password", admin_password)]:
        if value:
            ET.SubElement(variables, "environmentVariable", name=name, value=value)
    config.write("web.config", encoding="utf-8", xml_declaration=True)
else:
    print("::warning::Auth disabled until MONSTERASP_DB_PASSWORD and JWT_KEY are configured.")
def remote_digest(client, name):
    digest = hashlib.sha256()
    try:
        client.retrbinary("RETR " + name, digest.update)
    except ftplib.error_perm as error:
        if str(error).startswith("550"):
            return None
        raise
    return digest.hexdigest()


def safe_name(name):
    # The target is Windows. Never interpret server metadata as absolute paths,
    # parent traversal, alternate data streams, or FTP commands.
    return (all(part and not part.endswith((" ", ".")) for part in name.split("/"))
            and not any(ch in "\\:" or ord(ch) < 32 for ch in name)
            and name.lower() not in {manifest, "app_offline.htm", "web.config"})


def sync():
    files = {p.as_posix(): hashlib.sha256(p.read_bytes()).hexdigest()
             for p in sorted(Path(".").rglob("*")) if p.is_file() and p != Path("web.config")}
    previous = transfer("Read manifest", previous_files)
    pending = previous.pop(":pending", None)
    verify = not previous or pending is not None or os.getenv("VERIFY_REMOTE") == "true"
    if pending is not None:
        # A previous run may have stopped after creating a new file.
        previous.update(pending)
    if not all(safe_name(name) for name in previous.keys() | files.keys()):
        raise ValueError("Invalid deployment path")
    changed = []
    for name, digest in files.items():
        actual = previous.get(name)
        if verify:
            actual = transfer(name, lambda c: remote_digest(c, name))
        if actual != digest:
            changed.append(name)

    # Compare the rendered configuration directly over FTPS. Never persist its digest.
    if transfer("Check configuration", lambda c: remote_digest(c, "web.config")) != hashlib.sha256(Path("web.config").read_bytes()).hexdigest():
        changed.append("web.config")

    current_names = {name.casefold() for name in files}
    deleted = []
    for name in sorted(previous):
        if name.casefold() in current_names:
            continue
        actual = transfer(name, lambda c: remote_digest(c, name))
        if actual is not None and actual == previous[name]:
            deleted.append(name)
        elif actual is not None:
            print(f"Preserving externally modified file {name}")

    print(f"Package changes: {len(changed)} uploads, {len(deleted)} deletions.")
    if not changed and not deleted:
        if previous != files or pending is not None:
            transfer("Save manifest", lambda c: save_manifest(c, files))
        return

    # Keep ownership information through interruptions. A retry verifies actual bytes.
    if any(name != "web.config" for name in changed) or deleted:
        journal = previous | {":pending": {n: files[n] for n in changed if n in files}}
        transfer("Record pending changes", lambda c: save_manifest(c, journal))
    offline = any(not name.startswith("wwwroot/") for name in changed + deleted)
    try:
        if offline:
            transfer("Maintenance", lambda c: c.storbinary("STOR app_offline.htm", io.BytesIO(b"Deployment in progress")))
            time.sleep(5)
        for name in changed:
            print(f"Uploading {name}", flush=True)
            transfer(name, lambda c: upload(c, Path(name)))
        for name in deleted:
            print(f"Deleting {name}", flush=True)
            transfer(name, lambda c: c.delete(name))
    finally:
        if offline:
            transfer("Resume site", lambda c: c.delete("app_offline.htm"))
    if previous != files or pending is not None or deleted or any(n in files for n in changed):
        transfer("Save manifest", lambda c: save_manifest(c, files))


try:
    sync()
finally:
    if ftp is not None:
        ftp.close()
