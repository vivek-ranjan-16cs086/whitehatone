"""Exercise the deployment script without connecting to a server."""
import contextlib
import ftplib
import io
import os
import runpy
import tempfile
from pathlib import Path
from unittest.mock import patch


class Server:
    files = {}
    writes = []
    fail = None

    def connect(self, *args):
        pass

    login = prot_p = close = cwd = connect

    def retrbinary(self, command, write):
        name = command[5:]
        if name not in self.files:
            raise ftplib.error_perm("550 Missing")
        write(self.files[name])

    def storbinary(self, command, stream, **kwargs):
        name = command[5:]
        if self.fail == name:
            raise ftplib.error_perm("530 Test failure")
        self.writes.append(name)
        self.files[name] = stream.read()

    def delete(self, name):
        del self.files[name]


script = Path(__file__).resolve().with_name("deploy.py")
original = Path.cwd()
server = Server()


def deploy(full=False):
    server.writes.clear()
    os.environ["FULL_UPLOAD"] = str(full).lower()
    try:
        with contextlib.redirect_stdout(io.StringIO()):
            runpy.run_path(str(script))
    finally:
        os.chdir(root)
    assert "app_offline.htm" not in server.files
    return [name for name in server.writes if name.endswith((".js", ".dll", ".config"))]


with tempfile.TemporaryDirectory() as root, patch("ftplib.FTP_TLS", return_value=server), \
        patch("time.sleep"), patch.dict(os.environ, {"FTP_PASSWORD": "fixture"}, clear=True):
    try:
        os.chdir(root)
        Path("publish/wwwroot").mkdir(parents=True)
        Path("publish/web.config").write_text("<configuration/>")
        Path("publish/wwwroot/app.js").write_text("sample")
        dll = Path("publish/app.dll")
        dll.write_bytes(b"first")
        all_files = ["app.dll", "wwwroot/app.js", "web.config"]
        assert deploy() == all_files
        assert deploy() == ["web.config"]
        dll.write_bytes(b"other")
        assert deploy() == ["app.dll", "web.config"]
        assert deploy(full=True) == all_files
        server.fail = "web.config"
        try:
            deploy()
            raise AssertionError("Failure must propagate")
        except ftplib.error_perm:
            assert "app_offline.htm" not in server.files
        server.fail = None
        assert deploy() == all_files
    finally:
        os.chdir(original)
