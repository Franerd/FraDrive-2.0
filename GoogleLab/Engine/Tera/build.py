"""Build the two experimental TeraBox motors in a disposable rclone checkout."""
import hashlib
import os
from pathlib import Path
import shutil
import subprocess
import sys

root, overlay = (Path(p).resolve() for p in sys.argv[1:])
source = Path(__file__).resolve().parent
files = {
    'api.go': 'b52abbf02e8522b98219104da3c0cd2e949c64ba326e1d700400340c215a7841',
    'api/errors.go': '38c5f1ff551519bab8fb48bc9a66f98b3f37b0244a16c8ed6e051cd474f0259e',
    'api/types.go': 'e2b6025ea58be9706331e2ea2e56d029e7fc662f9f4955b69a23fe5b7dffea28',
    'terabox.go': '295710ba3c4104d10011cc6e5e65b2dbce11bb8380903b46c86da5b876b7c465',
    'terabox_test.go': '3754c986530afbcc178470439935482998b4c74e84f78c3da93694cabf032dfa',
    'util.go': 'e07e698145d961f9004c7655de860c05e22ff5cefb631103302c000671dae5f0',
}
payload = {}
for name, expected in files.items():
    data = (overlay/'overlay/backend/terabox'/name).read_bytes().replace(b'\r\n',b'\n')
    if hashlib.sha256(data).hexdigest() != expected:
        sys.exit('Unexpected TeraBox source: '+name)
    payload[name] = data
for name in ['tera.exe','TeraMotor.exe','fdnames.exe','teraread.go','teraqa.go','backend/terabox']:
    if (root/name).exists():
        sys.exit('Use a new checkout')
# The auxiliary fdnames build uses the legacy Windows checkout settings.
# Compile the writer in a separate, disposable LF tree. Never rewrite user sources.
import tempfile
def run(*args, cwd):
    subprocess.run(args, cwd=cwd, check=True, env=dict(os.environ, CGO_ENABLED='0'))

run('powershell.exe','-NoProfile','-File',str(source.parent/'Build.ps1'),
    '-Source',str(root),cwd=root)
def build(tree, entry, output, expected):
    for name,data in payload.items():
        target=tree/'backend/terabox'/name
        target.parent.mkdir(parents=True,exist_ok=True)
        target.write_bytes(data)
    main=(source/entry).read_bytes().replace(b'\r\n',b'\n')
    if entry=='teraqa.go':
        run('git','-c','core.autocrlf=false','apply',str(source/'create-only.patch'),cwd=tree)
        main=main.replace(b'\n',b'\r\n')
    (tree/entry).write_bytes(main)
    run('go','build','-mod=readonly','-trimpath','-buildvcs=false','-tags','cmount','-o',output,entry,cwd=tree)
    actual=hashlib.sha256((tree/output).read_bytes()).hexdigest()
    print(output,actual,flush=True)
    if actual!=expected:
        sys.exit('Unexpected motor hash: '+output)
    if tree!=root:
        shutil.copyfile(tree/output,root/output)

# Preserve the existing read-only binary (Windows checkout, LF entry point).
build(root,'teraread.go','tera.exe','01595dd5f971772070d7d007f6a3b9d30ee66f9660adcdecac9f4fe1bc765e07')
# The qualified writer uses an LF checkout and CRLF entry point.
with tempfile.TemporaryDirectory(dir=root.parent) as tmp:
    work=Path(tmp)
    run('git','-c','core.autocrlf=false','-c','advice.detachedHead=false','clone','-q','--no-hardlinks',str(root),str(work),cwd=root.parent)
    if subprocess.check_output(['git','rev-parse','HEAD'],cwd=work).strip()!=b'90b51bb9bccc1df9ab0edb9524b30345315ab00b':
        sys.exit('Unexpected rclone revision')
    run('git','-c','core.autocrlf=false','apply',str(source.parent/'names.patch'),cwd=work)
    run('gofmt','-w','vfs/dir.go','fra.go','vfs/fra_names.go','vfs/fra_names_test.go',cwd=work)
    build(work,'teraqa.go','TeraMotor.exe','a005bc466505afe8b2e834f0148c9fd3a0901e92e5b6081a047be02fa8a176cd')
    # Separate laboratory executable. Leave the qualified writer unchanged.
    if os.environ.get("FRA_TERA_DIRECT_QA") == "1":
        entry = work / "teraqa.go"
        entry.write_bytes(entry.read_bytes().replace(
            b'cmd/copyto"', b'cmd/copyto"\r\n_ "github.com/rclone/rclone/cmd/moveto"'))
        run('go','build','-mod=readonly','-trimpath','-buildvcs=false','-tags','cmount',
            '-o','DirectMotor.exe','teraqa.go',cwd=work)
        binary = work / 'DirectMotor.exe'
        if hashlib.sha256(binary.read_bytes()).hexdigest() != '8224a277d804e51da00c4c2654a19fc97a56833400f03e1b2b6d18314d3d2a5e':
            sys.exit('Unexpected direct test motor hash')
        shutil.copyfile(binary, root / binary.name)
