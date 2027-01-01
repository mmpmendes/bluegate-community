#!/usr/bin/env python3
"""Internal missing logical key commit and rollback qualification on isolated disposable DBs."""
import json,os
SELECTOR="BLUEGATE_PG_CLUSTER_MISSING_KEY_NATIVE_EXECUTION_ONLY"
active={k for k,v in os.environ.items() if k.startswith("BLUEGATE_") and k.endswith("_ONLY") and v=="1"}
if active != {SELECTOR} or os.environ.get("BLUEGATE_LAB_TERMS_ACCEPTED")!="1" or not __debug__:
    raise SystemExit("Only the exact isolated missing key transaction qualification selector is supported")
import run as h
from pg_cluster_normal_fixture import pair,check_created
from pg_cluster_missing_key_native import CASES,SCHEMA

def main():
    h.cmd(["docker","image","inspect",h.PG_IMAGE])
    for case in CASES:
        with pair(h,case,False) as lab:
            src,dst=lab.names;before_src,before_dst=lab.snapshot(src),lab.snapshot(dst)
            public_src,public_dst=lab.public(src),lab.public(dst)
            with lab.restored() as restored:
                restored_connection,_,_,_=restored;sp,tp=lab.ports;t,k,_,kind=case
                request=dict(source=lab.conn(sp),target=lab.conn(tp),restore=restored_connection,owner=lab.conn(tp,True),nonce=lab.nonce,
                             schema=SCHEMA,table=t,column="id",constraint=k,kind=kind)
                output=h.cmd([str(h.DOTNET),str(h.PG_CHECK_OBSERVER_HARNESS),"--cluster-missing-key-native-execution-lab"],
                             input=json.dumps(request)+"\n",timeout=200)
                for line in output.splitlines():
                    h.check(line.startswith("PASS "),kind+": "+line.removeprefix("PASS "))
                h.check(len(output.splitlines())==7,kind+": all seven native typed execution assertions")
                check_created(before_src,before_dst,lab.snapshot(dst),case)
                h.check(True,kind+": native exact new key and index, no other raw change or target data replacement")
                h.check(lab.snapshot(src)==before_src,kind+": independent source unchanged")
                h.check(lab.public(src)==public_src and lab.public(dst)==public_dst,kind+": unrelated public data intact")
    print(f"Missing clustered key native typed execution: {h.N} checks",flush=True)
if __name__=="__main__":main()
