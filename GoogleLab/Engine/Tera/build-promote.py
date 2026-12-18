"""Build an isolated laboratory motor, without changing either qualified executable."""
import ast
import hashlib
import os
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile

source = Path(__file__).resolve().parent
root, overlay, output = (Path(x).resolve() for x in sys.argv[1:])
def run(*args, cwd):
    subprocess.run(args, cwd=cwd, check=True, env=dict(os.environ, CGO_ENABLED='0'))

# Reuse the pinned upstream manifest, never execute the original build script.
tree = ast.parse((source / 'build.py').read_text(encoding='utf-8'))
files = next(ast.literal_eval(n.value) for n in tree.body if isinstance(n, ast.Assign) and any(isinstance(t, ast.Name) and t.id == 'files' for t in n.targets))
if subprocess.check_output(['git', '-C', str(root), 'rev-parse', 'HEAD']).strip() != b'90b51bb9bccc1df9ab0edb9524b30345315ab00b':
    sys.exit('unexpected rclone revision')
with tempfile.TemporaryDirectory(dir=root.parent) as tmp:
    work = Path(tmp)
    run('git','-c','core.autocrlf=false','-c','advice.detachedHead=false','clone','-q','--no-hardlinks',str(root),str(work),cwd=root.parent)
    for name, expected in files.items():
        data = (overlay/'overlay/backend/terabox'/name).read_bytes().replace(b'\r\n',b'\n')
        if hashlib.sha256(data).hexdigest() != expected: sys.exit('unexpected source: '+name)
        dst = work/'backend/terabox'/name
        dst.parent.mkdir(parents=True,exist_ok=True)
        dst.write_bytes(data)
    run('git','-c','core.autocrlf=false','apply',str(source.parent/'names.patch'),cwd=work)
    run('git','-c','core.autocrlf=false','apply',str(source/'create-only.patch'),cwd=work)
    run('gofmt','-w','vfs/dir.go','fra.go','vfs/fra_names.go','vfs/fra_names_test.go',cwd=work)
    dst=work/'backend/terabox/fra_promote.go'
    dst.write_bytes((source/'fra_promote.go').read_bytes().replace(b'\r\n',b'\n'))
    api=work/'backend/terabox/api.go'
    data=api.read_bytes()
    old=b'if operation == "copy" {'
    new=b'if operation == "copy" || (operation == "move" && len(items) == 1 && items[0].OnDuplicate == "fail") {'
    assert data.count(old) == 1
    api.write_bytes(data.replace(old,new))
    run('gofmt','-w',str(dst),cwd=work)
    main=(source/'teraqa.go').read_bytes().replace(b'\r\n',b'\n')
    main=main.replace(b'cmd/copyto"',b'cmd/copyto"\n_ "github.com/rclone/rclone/cmd/backend"')
    (work/'terapromote.go').write_bytes(main.replace(b'\n',b'\r\n'))
    run('go','build','-mod=readonly','-trimpath','-buildvcs=false','-tags','cmount','-o','PromoteMotor.exe','terapromote.go',cwd=work)
    digest=hashlib.sha256((work/'PromoteMotor.exe').read_bytes()).hexdigest()
    print('PromoteMotor.exe',digest,flush=True)
    if digest != '18d586430d5887e7249303be035c02770812c11becb0ff8bbce8b22a161248a8': sys.exit('Unexpected promote motor hash')
    if output.exists(): sys.exit('Output already exists')
    shutil.copyfile(work/'PromoteMotor.exe',output)
