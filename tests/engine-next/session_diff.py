"""Compare two deterministic session implementations using numbered in-memory fixtures.
Never starts an AI, Worker, OS pipe bridge, network listener, or sandbox. R3's session
source is unmodified; only its sealed OS transport is replaced by the fixture provider.
"""
import argparse,hashlib,json,os,runpy,subprocess,sys,tempfile
from pathlib import Path
from types import SimpleNamespace
from xml.sax.saxutils import escape

HERE=Path(__file__).resolve().parent
ROOT=HERE.parents[1]
sys.path.insert(0,str(ROOT/'tests/contracts'))
gate=SimpleNamespace(**runpy.run_path(str(ROOT/'tests/contracts/run_engine_diff.py')))

def main():
    p=argparse.ArgumentParser(description=__doc__)
    p.add_argument('--baseline-root',type=Path,required=True)
    p.add_argument('--dotnet',type=Path,required=True)
    p.add_argument('--runtime',type=Path,required=True)
    a=p.parse_args()
    sdk=a.dotnet.resolve(strict=True)
    rt=a.runtime.resolve(strict=True)
    source=a.baseline_root.resolve(strict=True)
    m=json.loads((ROOT/'contracts/r3-baseline.json').read_bytes())
    gate.c.need(m['r3_source_commit']==gate.c.SOURCE_COMMIT,"bad baseline pin")
    base=HERE/'.runs'
    base.mkdir(exist_ok=True)
    gate.c.need(base.resolve()==base and not base.is_symlink(),"unsafe receipt path")
    work=Path(tempfile.mkdtemp(prefix='session-',dir=base))
    print('Evidence:',work.relative_to(ROOT).as_posix(),flush=True)
    env={k:v for k,v in os.environ.items() if not k.upper().startswith(('TSR_','ASPNETCORE_',
        'DOTNET_STARTUP_HOOKS','DOTNET_ADDITIONAL_DEPS','MSBUILDSDKSPATH','MSBUILD_EXE_PATH'))}
    env.update(DOTNET_CLI_HOME=str(work/'home'),DOTNET_CLI_TELEMETRY_OPTOUT='1',DOTNET_NOLOGO='1',
        NUGET_PACKAGES=str(work/'nuget'),DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE='true')
    config=work/'NuGet.Config'
    config.write_text('<configuration><packageSources><clear /></packageSources></configuration>',encoding='utf-8')
    reports=[]
    for variant in ('reference','candidate'):
        folder=work/variant;folder.mkdir()
        symbols=''
        if variant=='reference':
            omitted=[]
            for file,sha in m['frozen']['engine'].items():
                if file.endswith('/Integration/Ai/AiProcessBridge.cs'):
                    omitted.append(file);continue
                gate.copy_one(source,folder,file,allow=sha)
            gate.c.need(len(omitted)==1,'process transport not excluded')
            for file,sha in m['frozen']['fixtures'].items():gate.copy_one(source,folder,file,allow=sha)
            inputs='<Compile Include="game/Assets/Game/**/*.cs" />'
            symbols='<DefineConstants>REFERENCE</DefineConstants>'
        else:
            link=ROOT/'src/engine-next/EngineNext.csproj'
            inputs='<ProjectReference Include="'+escape(str(link),{'"': '&quot;'})+'" />'
        (folder/'ProtocolCases.cs').write_bytes((HERE/'ProtocolCases.cs.txt').read_bytes())
        project=folder/'ProtocolCases.csproj'
        project.write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><OutputType>Exe</OutputType>'
            '<TargetFramework>net10.0</TargetFramework><ImplicitUsings>enable</ImplicitUsings>'
            '<EnableDefaultCompileItems>false</EnableDefaultCompileItems><Nullable>annotations</Nullable>'+symbols+
            '</PropertyGroup><ItemGroup><Compile Include="ProtocolCases.cs" />'+inputs+'</ItemGroup></Project>',encoding='utf-8')
        build=work/('build-'+variant)
        gate.execute([str(sdk),'build',str(project),'-c','Release','--disable-build-servers','--nologo',
                      '--artifacts-path',str(build),'-p:RestoreConfigFile='+str(config)],
                      cwd=work,env=env,log=work/(variant+'-build.txt'))
        binary=build/'bin/ProtocolCases/release/ProtocolCases.dll'
        run=subprocess.run([str(rt),str(binary),str(work/'reference')],cwd=work,env=env,capture_output=True,timeout=150)
        (work/(variant+'-out.txt')).write_bytes(run.stdout)
        (work/(variant+'-checks.txt')).write_bytes(run.stderr)
        gate.c.need(run.returncode==0,variant+' failed: '+run.stderr[:1200].decode('utf-8','replace'))
        if variant=='candidate':gate.c.need(b'M4_WIRE_BOUNDARIES_PASS' in run.stderr,'wire checks incomplete')
        reports.append(run.stdout.splitlines())
    gate.c.need(len(reports[0])==len(reports[1])==15,'missing session cases')
    for i,(before,after) in enumerate(zip(*reports)):
        gate.c.need(before==after,f'session mismatch on case {i+1}: {before!r} != {after!r}')
    record={'status':'PASS','reference':m['r3_source_commit'],'case_count':len(reports[0]),
        'wire_only_checks':'PASS','case_digest':hashlib.sha256(b'\n'.join(reports[0])).hexdigest(),
        'limits':'Synthetic deterministic duplex; no OS program launch, real limits, jail or actual Worker.'}
    (work/'summary.json').write_text(json.dumps(record,indent=2)+'\n',encoding='utf-8')
    print('M4_SESSION_PASS',record['case_count'],'cases, wire checks PASS')

if __name__=='__main__':main()
