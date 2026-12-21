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

    def nlst(self):
        return list(self.files)

    def delete(self, name):
        del self.files[name]


script = Path(__file__).resolve().with_name("deploy.py")
original = Path.cwd()
server = Server()


def deploy(verify=False):
    server.writes.clear()
    os.environ["VERIFY_REMOTE"] = str(verify).lower()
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
        Path("publish/web.config").write_text("<configuration><aspNetCore/></configuration>")
        Path("publish/wwwroot/app.js").write_text("sample")
        dll = Path("publish/app.dll")
        dll.write_bytes(b"first")
        all_files = ["app.dll", "wwwroot/app.js", "web.config"]
        assert deploy() == all_files
        assert deploy() == []
        assert not server.writes
        dll.write_bytes(b"other")
        assert deploy() == ["app.dll"]
        assert deploy(verify=True) == []
        assert not server.writes
        server.files.pop("app.dll")
        assert deploy(verify=True) == ["app.dll"]

        server.files["unrelated.txt"] = b"keep"
        Path("publish/wwwroot/app.js").rename("publish/wwwroot/new.js")
        assert deploy() == ["wwwroot/new.js"]
        assert "wwwroot/app.js" not in server.files
        assert "app_offline.htm" not in server.writes
        Path("publish/wwwroot/new.js").unlink()
        assert deploy() == []
        assert "wwwroot/new.js" not in server.files
        assert server.files["unrelated.txt"] == b"keep"

        # Populate a missing manifest without retransmitting matching files.
        server.files.pop("whitehatone-deploy-v1.manifest")
        assert deploy() == []
        assert "app_offline.htm" not in server.writes
        server.files["web.config"] = b"host-managed"
        assert deploy(verify=True) == []
        assert not server.writes
        dll.write_bytes(b"next")
        server.fail = "app.dll"
        try:
            deploy()
            raise AssertionError("Failure must propagate")
        except ftplib.error_perm:
            assert "app_offline.htm" not in server.files
        server.fail = None
        assert deploy() == ["app.dll"]
        assert server.files["web.config"] == b"host-managed"
        server.files["app.dll"] = b"external"
        dll.unlink()

        assert deploy() == []
        assert server.files["app.dll"] == b"external"
    finally:
        os.chdir(original)
