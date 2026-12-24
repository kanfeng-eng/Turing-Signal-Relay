from pathlib import Path
import hashlib,sys,tempfile,zipfile,tarfile,os,subprocess,shutil,json
from xml.etree import ElementTree as ET
here=Path(__file__).resolve().parent
src=here/'Turing-Signal-Relay-2893be82-r2-source.zip';linux=here/'Turing-Signal-Relay-2893be82-r2-linux-offline.tar.gz'
sha=lambda p:hashlib.sha256(p.read_bytes()).hexdigest()
assert sha(src)=='99dfb33c7f545f7626c9cbb55b76830e31d8a5331c2a6095b53c3cfacbd28fcd'
assert sha(linux)=='4eacac0e448aa728de2cba32350e6228d911d0ab212027758447a5e96d841ddd'
d=Path(tempfile.mkdtemp(prefix='tsr-clean-r2-'))
print(d,flush=True)
with zipfile.ZipFile(src) as z:
    assert all(i.filename.startswith('Turing-Signal-Relay/platform-release/') and '..' not in i.filename for i in z.infolist())
    z.extractall(d)
p=d/'Turing-Signal-Relay/platform-release'
files=json.loads((p/'SOURCE-MANIFEST.json').read_text(encoding='utf8'))['files']
for k,v in files.items():assert sha(p/k)==v
env={**os.environ,'DOTNET_CLI_TELEMETRY_OPTOUT':'1','DOTNET_NOLOGO':'1','DOTNET_SKIP_FIRST_TIME_EXPERIENCE':'1','DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE':'true','DOTNET_MULTILEVEL_LOOKUP':'0','DOTNET_ROOT':r'D:\ExampleUser\dotnet10','DOTNET_CLI_HOME':str(d/'home'),'NUGET_PACKAGES':str(Path.home()/'.nuget/packages')}
def run(*args):
    proc=subprocess.run(args,cwd=p,env=env,capture_output=True,timeout=150)
    out=(proc.stdout+proc.stderr).decode('utf-8',errors='replace')
    print(out.strip()[-1400:],flush=True)
    if proc.returncode!=0:raise RuntimeError(str(args[1:3]))
def guard(target=None):
    run(sys.executable,'-X','utf8','tests/verify_worker_inputs.py',*([str(target)] if target else []))
    run(sys.executable,'-X','utf8','tests/verify_webroot.py',*([str(target/'platform/wwwroot'),'--observer'] if target else []))
guard()
dotnet=Path(env['DOTNET_ROOT'])/'dotnet.exe'
config=d/'NuGet.Config'
root=ET.Element('configuration')
up=ET.SubElement(root,'packageSources')
ET.SubElement(up,'clear')
ET.SubElement(up,'add',{'key':'local_offline','value':env['NUGET_PACKAGES']})
ET.ElementTree(root).write(config,encoding='utf-8',xml_declaration=True)
out=d/'out'
for name in ('Platform','Worker'):
    project=f'server/{name}/{name}.csproj'
    run(dotnet,'restore',project,'-r','linux-x64','--locked-mode','--configfile',config,'-p:NuGetAuditMode=all','-warnaserror:NU1900,NU1901,NU1902,NU1903,NU1904,NU1905')
    run(dotnet,'publish',project,'--no-restore','-c','Release','-r','linux-x64','--self-contained','false','--disable-build-servers','-o',out/name.lower())
assert sha(out/'platform/Evaluation.dll')==sha(out/'worker/Evaluation.dll')
for name in ('protocol/relay-full-config.json','world/map-v1.json'):
    target=out/'fixtures'/name;target.parent.mkdir(exist_ok=True,parents=True);shutil.copyfile(p/'fixtures'/name,target)
with tarfile.open(linux) as t:
    for m in t:
        assert m.isfile() and not m.name.startswith('/') and '..' not in m.name
        if m.name.startswith('platform/wwwroot/observer/'):
            target=out/m.name;target.parent.mkdir(parents=True,exist_ok=True)
            target.write_bytes(t.extractfile(m).read())
guard(out)
for k,v in files.items():assert sha(p/k)==v
print("PASS: independent clean-source linux-x64 publish + old approved observer assets + webroot and both known-good worker inputs; no execution on Linux",flush=True)