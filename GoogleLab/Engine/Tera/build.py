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
subprocess.run(['powershell.exe','-NoProfile','-File',str(source.parent/'Build.ps1'),
                '-Source',str(root)],check=True)
for name,data in payload.items():
    target = root/'backend/terabox'/name
    target.parent.mkdir(parents=True,exist_ok=True)
    target.write_bytes(data)
for entry, output in [('teraread.go','tera.exe'),('teraqa.go','TeraMotor.exe')]:
    shutil.copyfile(source/entry,root/entry)
    subprocess.run(['go','build','-mod=readonly','-trimpath','-buildvcs=false','-tags','cmount',
                    '-o',output,entry],cwd=root,env=dict(os.environ,CGO_ENABLED='0'),check=True)
    print(output,hashlib.sha256((root/output).read_bytes()).hexdigest(),flush=True)
