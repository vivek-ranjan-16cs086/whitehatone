"""Interactive production setup. Run locally, never in GitHub Actions."""
import base64
import ftplib
import getpass
import http.client
import io
import json
import secrets
import ssl
import sys
import time
import xml.etree.ElementTree as ET
from contextlib import closing


def connect(password):
    ftp = ftplib.FTP_TLS(context=ssl.create_default_context(), timeout=45)
    ftp.connect("site120119.siteasp.net", 21)
    ftp.login("site120119", password)
    ftp.prot_p()
    ftp.cwd("/wwwroot")
    return ftp


def read_config(ftp):
    data = io.BytesIO()
    ftp.retrbinary("RETR web.config", data.write)
    return data.getvalue()


def install(password, data):
    with closing(connect(password)) as ftp:
        ftp.storbinary("STOR web.config", io.BytesIO(data))
        if read_config(ftp) != data:
            raise RuntimeError("Configuration verification failed")


def render(original, database, email, password):
    root = ET.fromstring(original)
    host = root.find(".//aspNetCore")
    if host is None:
        raise ValueError("Missing IIS application")
    env = host.find("environmentVariables")
    if env is None:
        env = ET.SubElement(host, "environmentVariables")
    for entry in list(env):
        if entry.get("name", "").lower() in {"database__password", "superadmin__email", "superadmin__password"}:
            env.remove(entry)
    if not any(e.get("name", "").lower() == "jwt__key" and e.get("value") for e in env):
        ET.SubElement(env, "environmentVariable", name="Jwt__Key",
                      value=base64.b64encode(secrets.token_bytes(32)).decode())
    ET.SubElement(env, "environmentVariable", name="Database__Password", value=database)
    permanent = ET.tostring(root, encoding="utf-8", xml_declaration=True)
    ET.SubElement(env, "environmentVariable", name="SuperAdmin__Email", value=email)
    ET.SubElement(env, "environmentVariable", name="SuperAdmin__Password", value=password)
    return permanent, ET.tostring(root, encoding="utf-8", xml_declaration=True)


def api(path, body=None, token=None):
    for attempt in range(8):
        time.sleep(3)
        with closing(http.client.HTTPSConnection("whitehatone.tryasp.net", timeout=30)) as site:
            headers = {"Content-Type": "application/json"}
            if token:
                headers["Authorization"] = "Bearer " + token
            site.request("POST" if body else "GET", "/api/v1/" + path, body, headers)
            response = site.getresponse()
            if response.status == 200:
                return json.load(response)
            if response.status not in (502, 503, 504):
                break
    raise RuntimeError("API verification failed")


def main():
    if not sys.stdin.isatty():
        sys.exit("Run in an interactive terminal.")
    email = input("SuperAdmin email: ").strip()
    if email.count("@") != 1 or not all(email.split("@")):
        sys.exit("Invalid email.")
    ftp_password = getpass.getpass("MonsterASP FTP password: ")
    with closing(connect(ftp_password)) as ftp:
        if "app_offline.htm" in ftp.nlst():
            sys.exit("Wait until deployment finishes.")
        original = read_config(ftp)
    database = getpass.getpass("MonsterASP MySQL password: ")
    password = getpass.getpass("New production admin password (12-128 characters): ")
    if not database or password in (ftp_password, database) or not 12 <= len(password) <= 128 or not all(
            any(check(ch) for ch in password) for check in
            (str.isupper, str.islower, str.isdigit, lambda ch: not ch.isalnum())):
        sys.exit("Use a separate password with uppercase, lowercase, digit and symbol.")
    if password != getpass.getpass("Confirm admin password: "):
        sys.exit("Passwords differ.")
    permanent, temporary = render(original, database, email, password)
    body = json.dumps({"email": email, "password": password})
    verified = False
    try:
        install(ftp_password, temporary)
        token = api("auth/login", body)["accessToken"]
        account = api("me", token=token)
        verified = account["email"].casefold() == email.casefold() and "SuperAdmin" in account["roles"]
    finally:
        for attempt in range(3):
            try:
                install(ftp_password, permanent if verified else original)
                break
            except Exception:
                if attempt == 2:
                    sys.exit("Cleanup failed. Check web.config in MonsterASP immediately and remove both SuperAdmin settings.")
                time.sleep(3)
    if not verified or "SuperAdmin" not in api("me", token=token)["roles"]:
        sys.exit("SuperAdmin role was not verified.")
    print("Verified SuperAdmin. Temporary admin settings removed.")


if __name__ == "__main__":
    try:
        main()
    except Exception as exc:
        sys.exit("Setup failed (" + type(exc).__name__ + "). Check credentials, hosting logs and HTTPS.")
