"""Build a separate TeraBox direct motor from the pinned overlay."""
import ast
import hashlib
import os
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile

source=Path(__file__).resolve().parent
root, overlay, output=(Path(x).resolve() for x in sys.argv[1:])
if output.exists(): sys.exit("Output exists")
def run(*args,cwd):
    subprocess.run(args,cwd=cwd,check=True,env=dict(os.environ,CGO_ENABLED="0"))
tree=ast.parse((source/"build.py").read_text(encoding="utf-8"))
files=next(ast.literal_eval(n.value) for n in tree.body if isinstance(n,ast.Assign) and any(isinstance(t,ast.Name) and t.id=="files" for t in n.targets))
if subprocess.check_output(["git","-C",str(root),"rev-parse","HEAD"]).strip()!=b"90b51bb9bccc1df9ab0edb9524b30345315ab00b": sys.exit("Unexpected upstream")
with tempfile.TemporaryDirectory(dir=root.parent) as tmp:
    work=Path(tmp)
    run("git","-c","core.autocrlf=false","-c","advice.detachedHead=false","clone","-q","--no-hardlinks",str(root),str(work),cwd=root.parent)
    for name,expected in files.items():
        data=(overlay/"overlay/backend/terabox"/name).read_bytes().replace(b"\r\n",b"\n")
        if hashlib.sha256(data).hexdigest()!=expected: sys.exit("Unexpected overlay: "+name)
        dst=work/"backend/terabox"/name
        dst.parent.mkdir(parents=True,exist_ok=True)
        dst.write_bytes(data)
    run("git","-c","core.autocrlf=false","apply",str(source.parent/"names.patch"),cwd=work)
    run("git","-c","core.autocrlf=false","apply",str(source/"create-only.patch"),cwd=work)
    dst=work/"backend/terabox/fra_direct.go"
    dst.write_bytes((source/"fra_direct.go").read_bytes().replace(b"\r\n",b"\n"))
    api=work/"backend/terabox/api.go"
    data=api.read_bytes()
    for old,new in [
        (b"opts *rest.Opts, res any) error {",b"opts *rest.Opts, res any, once ...bool) error {"),
        (b"if IsInSlice(resp.StatusCode, retryErrorCodes) {",b"if len(once)==0 && IsInSlice(resp.StatusCode, retryErrorCodes) {"),
        (b"if api.ErrIsNum(err, 4000023, 450016) && !jsTokenRequested {",b"if len(once)==0 && api.ErrIsNum(err, 4000023, 450016) && !jsTokenRequested {"),
        (b"ok && len(prefix) > 0 && api.ErrIsNum(err, -6) {",b"ok && len(prefix) > 0 && len(once)==0 && api.ErrIsNum(err, -6) {"),
    ]:
        assert data.count(old)==1,old
        data=data.replace(old,new)
    api.write_bytes(data)
    run("gofmt","-w","vfs/dir.go","fra.go","vfs/fra_names.go","vfs/fra_names_test.go",str(dst),str(api),cwd=work)
    main=(source/"teraqa.go").read_bytes().replace(b"\r\n",b"\n")
    main=main.replace(b'cmd/copyto"',b'cmd/copyto"\n_ "github.com/rclone/rclone/cmd/backend"')
    (work/"teradirect.go").write_bytes(main.replace(b"\n",b"\r\n"))
    run("go","build","-mod=readonly","-trimpath","-buildvcs=false","-tags","cmount","-o","TeraDirect.exe","teradirect.go",cwd=work)
    digest=hashlib.sha256((work/"TeraDirect.exe").read_bytes()).hexdigest()
    print("TeraDirect.exe",digest,flush=True)
    if digest!="e82c96118ba9afb9100e5363f2ee3b67270d0428bb55c0c8332d7a766d9a5d1c": sys.exit("Unexpected direct motor hash")
    shutil.copyfile(work/"TeraDirect.exe",output)
