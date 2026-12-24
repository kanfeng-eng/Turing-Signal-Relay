CS="using System;\nusing System.IO;\nusing System.Collections.Generic;\nusing System.Threading;\nusing System.Threading.Tasks;\nusing System.Linq;\nusing Microsoft.EntityFrameworkCore;\nusing TuringSignalRelay;\nusing TuringSignalRelay.Evaluation;\n\nif (!OperatingSystem.IsWindows()) throw new Exception(\"Fixture-absence check runs in the Windows test environment only.\");\nstring root=Path.GetFullPath(args[0]);\nif (Directory.Exists(root) || Path.GetFileName(root)!=\"isolated-probe\") throw new Exception(\"New, empty fixture lab required\");\nDirectory.CreateDirectory(root);\nEnvironment.SetEnvironmentVariable(\"TSR_DATA\",Path.Combine(root,\"synthetic_db\"));\nEnvironment.SetEnvironmentVariable(\"TSR_REPOSITORY\",root);\nvar paths=new ContestPaths();\npaths.Initialize();\nstring cfg=\"fixtures/protocol/relay-full-config.json\",map=\"fixtures/world/map-v1.json\";\nstring A=\"aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa\",B=\"bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb\";\nstring C=\"cccccccccccccccccccccccccccccccc\",D=\"dddddddddddddddddddddddddddddddd\";\nvar options=new DbContextOptionsBuilder<ContestDb>().UseSqlite(paths.ConnectionString).Options;\nusing (var db = new ContestDb(options)) {\n    db.Database.EnsureCreated();\n    db.Teams.Add(new Team{Id=A,Name=\"Synthetic-A\"});\n    db.Teams.Add(new Team{Id=B,Name=\"Synthetic-B\"});\n    foreach (var pair in new[]{(A,C),(B,D)}) {\n        db.Submissions.Add(new Submission{Id=pair.Item2,TeamId=pair.Item1,DisplayName=\"Synthetic\",Status=\"ready\",Version=\"1\",SourceHash=new string('1',64),BinaryHash=new string('2',64)});\n        Directory.CreateDirectory(paths.File(\"submissions\",pair.Item2));\n        ContestJson.Write(paths.File(\"submissions\",pair.Item2,\"compilation.json\"),new CompilationResult(true,new string('1',64),new string('2',64),\"synthetic\",\"\",0,false,new string('3',64)));\n    }\n    await db.SaveChangesAsync();\n}\nasync Task TestMissing(string missing) {\n    var m=new ContestMatch{TeamAId=A,TeamBId=B,TeamASubmissionId=C,TeamBSubmissionId=D,Kind=\"official-ai\",Seed=17,RequestKey=Guid.NewGuid().ToString(\"N\")};\n    using(var db=new ContestDb(options)){db.Matches.Add(m);await db.SaveChangesAsync();}\n    for(int i=1;i<=2;i++) {\n        using var db=new ContestDb(options);\n        var p=new EvaluationProcessor(db,paths,new SandboxClient(paths));\n        if(!await p.ProcessOneAsync(CancellationToken.None)) throw new Exception(\"Not processed\");\n        var result=await db.Matches.AsNoTracking().SingleAsync(x=>x.Id==m.Id);\n        if(result.Status!=(i==1?\"queued\":\"failed\")||result.Attempts!=i|| !result.Diagnostic.Contains(Path.GetFileName(missing))||db.Artifacts.Any()||Directory.EnumerateFileSystemEntries(paths.File(result.ResultDirectory)).Any()) throw new Exception(\"Unexpected synthetic probe: \"+result.Diagnostic);\n        Console.WriteLine($\"MISSING {missing}: attempt {i} => {result.Status}, zero artifacts and zero game directories\");\n    }\n}\nvoid Stage(string name) {\n    string to=Path.Combine(root,name);Directory.CreateDirectory(Path.GetDirectoryName(to));\n    File.Copy(Path.Combine(args[1],name),to,false);\n}\nawait TestMissing(cfg); Stage(cfg); await TestMissing(map);Stage(map);\nvar config=ContestJson.Read<RelayConfig>(Path.Combine(root,cfg));\nvar world=ContestJson.Read<RelayMapData>(Path.Combine(root,map));\nvar front=RelayFrontlineDefinition.Configuration(config);\nvar resultHashes=new List<string>();\nforeach(var pair in new[]{(front,world),(front,world),(RelayDuelDefinition.Configuration(front),RelayDuelDefinition.Map())}) {\n    var engine=new RelayMatchEngine(pair.Item1,pair.Item2);\n    while(!engine.Completed && engine.Tick<9001) engine.Step(null,null);\n    if(!engine.Completed || engine.Tick!=pair.Item1.durationTicks)throw new Exception(\"Unexpected tick count\");\n    Console.WriteLine($\"EMPTY INPUTS ONLY {pair.Item1.featureSet}: {engine.Tick} ticks, digest {engine.StateHash()}\");\n    resultHashes.Add(engine.StateHash());\n}\nif(resultHashes[0]!=resultHashes[1])throw new Exception(\"Nondeterministic fixture probe\");\nConsole.WriteLine(\"PROBE PASSED; no AI, no sandbox calls, no live data, not a production evaluation.\");"
from pathlib import Path
import tempfile,os,shutil,hashlib,subprocess,tarfile
here=Path(__file__).resolve().parent
sdk=Path('D:/ExampleUser/dotnet10')
base=Path.home()/'AppData/Local/Temp/tsr-full-src-dqv4flye'
runtime=base/'runtime-win-10.0.16'
work=Path(tempfile.mkdtemp(prefix='tsr-fixtures-dryrun-'))
print('TEST_DIR',work,flush=True)
target=work/'probe';shutil.copytree(base/'Worker-patched',target)
assert not (target/'appsettings.Production.json').exists()
files={'fixtures/protocol/relay-full-config.json':'9be41709c81d75dca5727e15e110faa624dd827aa8a5ff678edb7aca5deb2821','fixtures/world/map-v1.json':'b7c5a97e3d61cfbac89719b554b005b95b3363ed46da41108468ebcf16459784'}
sha=lambda b:hashlib.sha256(b).hexdigest()
archive=here.parent/'full-platform-source-20261216/Turing-Signal-Relay-2893be82-linux-complete-offline.tar.gz'
assert sha(archive.read_bytes())=='4fbdf669315fe2c6a8018cd50f82fba7b0659185673e2bd6033d842863fe3573'
with tarfile.open(archive) as t:
    assert all(not any(z.endswith(k) for z in t.getnames()) for k in files)
    print('offline package missing both worker inputs',flush=True)
A=here.parent.parent;folder=here.parent/'aliyun-deploy-20261202/local-candidate'
f=here/'worker-fixtures'
for k,v in files.items():
    for source in (A,folder/'payload',folder/'payload-v2',folder/'sdk-public-stage'):assert sha((source/k).read_bytes())==v
    dest=f/k;dest.parent.mkdir(parents=True,exist_ok=True);dest.write_bytes((A/k).read_bytes())
    print(k,len(dest.read_bytes()),v,flush=True)
(f/'SHA256SUMS').write_bytes(''.join(v+'  '+k+'\n' for k,v in files.items()).encode())
with tarfile.open(f/'two-fixtures.tar','w',format=tarfile.USTAR_FORMAT) as t:
    for k in files:
        m=t.gettarinfo(str(f/k),arcname=k);m.uid=m.gid=0;m.mtime=0;m.uname=m.gname='';m.mode=0o644
        with (f/k).open('rb') as fh:t.addfile(m,fh)
print('two-fixtures.tar',sha((f/'two-fixtures.tar').read_bytes()),flush=True)
assert all(not x.is_symlink() for x in [target,runtime,f])
(target/'Probe.cs').write_bytes(CS.encode())
refs={}
for baseDir in (runtime/'shared/Microsoft.NETCore.App/10.0.16',runtime/'shared/Microsoft.AspNetCore.App/10.0.16'):
    for p in baseDir.glob('*.dll'):
        if p.name.startswith(('Microsoft.','System.')) and '.Native.' not in p.name and p.name not in ('Microsoft.DiaSymReader.Native.amd64.dll','Microsoft.DiaSymReader.Native.x64.dll'):refs[p.name]=p
for p in target.glob('*.dll'):
    if not p.name.startswith('Worker'):refs[p.name]=p
(target/'build.rsp').write_text('-nostdlib+\n-nologo\n-out:Probe.dll\n-target:exe\n'+''.join('-r:"'+str(p)+'"\n' for p in refs.values())+'Probe.cs\n',encoding='utf-8')
env={**os.environ,'DOTNET_CLI_TELEMETRY_OPTOUT':'1','DOTNET_NOLOGO':'1','DOTNET_SKIP_FIRST_TIME_EXPERIENCE':'1','DOTNET_MULTILEVEL_LOOKUP':'0'}
subprocess.run([sdk/'dotnet.exe',sdk/'sdk/10.0.403/Roslyn/bincore/csc.dll','@build.rsp'],cwd=target,env=env,check=True)
subprocess.run([runtime/'dotnet.exe','exec','--depsfile','Worker.deps.json','--runtimeconfig','Worker.runtimeconfig.json','Probe.dll',work/'isolated-probe',f],cwd=target,check=True,env=env,timeout=100)