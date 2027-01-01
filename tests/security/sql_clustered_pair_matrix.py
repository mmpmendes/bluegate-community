"""Finite ordinary positive SQL Server clustered pair matrix.
Each case launches fresh owned disposable servers and verifies cleanup.
No external endpoints, free-form SQL or permissions changes to existing accounts.
"""
from concurrent.futures import ThreadPoolExecutor
from itertools import product
import argparse
import hashlib
import json
import os
from pathlib import Path
import subprocess
import sys
import tempfile

CASES=tuple(f"{kind}-{order}-{a}{b}" for kind,order,a,b in product(("pk","uq"),("nm","mn"),("a","d"),("a","d")))

def main():
    p=argparse.ArgumentParser(description=__doc__)
    p.add_argument("mode",choices=("native","web"))
    p.add_argument("--workers",type=int,choices=(1,2),default=2)
    p.add_argument("--case",action="append",choices=CASES)
    args=p.parse_args()
    assert __debug__ and os.environ.get("BLUEGATE_LAB_TERMS_ACCEPTED")=="1"
    assert not any(k.startswith("BLUEGATE_") and k.endswith("_ONLY") and v=="1" for k,v in os.environ.items())
    assert "BLUEGATE_CLUSTERED_PAIR_CASE" not in os.environ
    cases=tuple(args.case or CASES)
    assert len(set(cases))==len(cases)
    root=Path(__file__).resolve().parents[2]
    tmp=Path(os.environ["DB_SECURITY_TMP"]).resolve()
    assert tmp.is_dir() and tmp!=root and root not in tmp.parents
    output=Path(tempfile.mkdtemp(prefix=f"clustered-pair-{args.mode}-",dir=tmp))
    selector=f"BLUEGATE_SQL_CLUSTERED_PAIR_{args.mode.upper()}_ONLY"
    fixture=Path(__file__).with_name(f"sql_clustered_pair_ordinary_{args.mode}.py")
    expected=17 if args.mode=="native" else 29
    print(f"Evidence directory: {output}",flush=True)
    def run(case):
        log=output/f"{case}.log"
        with log.open("wb") as f:
            r=subprocess.run([sys.executable,"-u",str(fixture)],cwd=root,env={**os.environ,selector:"1","BLUEGATE_CLUSTERED_PAIR_CASE":case,"PYTHONDONTWRITEBYTECODE":"1"},stdout=f,stderr=subprocess.STDOUT)
        contents=log.read_bytes();passed=sum(l.startswith(b"PASS ") for l in contents.splitlines())
        ok=r.returncode==0 and passed==expected
        print(f"{case}: {'PASS' if ok else 'FAIL'} {passed}/{expected}",flush=True)
        return {"case":case,"passed":passed,"expected":expected,"exit":r.returncode,"sha256":hashlib.sha256(contents).hexdigest(),"ok":ok}
    with ThreadPoolExecutor(max_workers=args.workers) as executor: results=list(executor.map(run,cases))
    receipt={"mode":args.mode,"cases":results,"ok":all(x["ok"] for x in results),"passed":sum(x["passed"] for x in results),"expected":expected*len(cases)}
    (output/"receipt.json").write_text(json.dumps(receipt,sort_keys=True,indent=2)+"\n")
    print(f"{receipt['passed']}/{receipt['expected']} checks; {sum(x['ok'] for x in results)}/{len(results)} cases",flush=True)
    return 0 if receipt["ok"] else 1

if __name__=="__main__":sys.exit(main())
