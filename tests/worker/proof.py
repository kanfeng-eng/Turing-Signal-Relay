"""R4 queue/atomic publish tests: generate disposable synthetic inputs. No sandbox, serve or production."""
import argparse, contextlib, json, tempfile, sys
from pathlib import Path

ROOT=Path(__file__).resolve().parents[2]
sys.path.insert(0,str(ROOT/"tests/migration"))
from roundtrip import clean_env, local_pg, run
def main():
    parser=argparse.ArgumentParser()
    parser.add_argument("--runtime",type=Path,required=True)
    parser.add_argument("--pg-bin",type=Path)
    a=parser.parse_args()
    env=clean_env()
    base=ROOT/"tests/acceptance/work"
    base.mkdir(parents=True,exist_ok=True)
    if base.resolve()!=base:raise ValueError("linked test root")
    fi=ROOT/"tests/acceptance/.artifacts/bin/LegacyFixture/release/LegacyFixture.dll"
    migrate=ROOT/"tools/migrate/bin/Release/net10.0/Migrate.dll"
    test=ROOT/"tests/worker/.build/bin/QueueProof/release/QueueProof.dll"
    with tempfile.TemporaryDirectory(prefix="worker-proof-",dir=base) as scratch:
        path=Path(scratch).resolve()
        if not path.name.startswith("worker-proof-") or path.parent!=base:raise ValueError("invalid scratch")
        old=path/"legacy"; out=path/"r4"
        run([a.runtime,fi,old,ROOT/"fixtures"],env=env,cwd=path)
        if json.loads((old/"fixture.json").read_text(encoding="utf-8"))["fakeFixture"] is not True:
            raise ValueError("only synthetic data")
        with (local_pg(a.pg_bin.resolve(strict=True),path) if a.pg_bin else contextlib.nullcontext((env,None))) as (scoped,_):
            flags=["--postgres"] if a.pg_bin else []
            run([a.runtime,migrate,"import","--source",old/"data","--sandbox",old/"sandbox","--dest",out,
                 "--fixture",*flags],env=scoped,cwd=path)
            if a.pg_bin:scoped=dict(scoped,TSR_QUEUE_PROOF_PG=scoped["TSR_POSTGRES"])
            print(run([a.runtime,test,old,out/"data",*flags],env=scoped,cwd=path),flush=True)
if __name__=="__main__":main()
