#!/usr/bin/env python3
"""Paired typed product rollback witness, no product commit or external DB."""
import json, os, sys
SELECTOR = "BLUEGATE_PG_CLUSTER_MISSING_KEY_ROLLBACK_ONLY"
active = {k for k,v in os.environ.items() if k.startswith("BLUEGATE_") and k.endswith("_ONLY") and v=="1"}
if active != {SELECTOR} or os.environ.get("BLUEGATE_LAB_TERMS_ACCEPTED")!="1" or not __debug__:
    raise SystemExit("Only the marked local disposable rollback witness may run")
import run as h
from pg_cluster_normal_fixture import pair
from pg_cluster_missing_key_native import CASES, SCHEMA

def main():
    h.cmd(["docker","image","inspect",h.PG_IMAGE])
    for case in CASES:
        with pair(h,case,False) as lab:
            src,dst=lab.names
            before_src,before_dst=lab.snapshot(src),lab.snapshot(dst)
            public_src,public_dst=lab.public(src),lab.public(dst)
            # Actual target restored on a third disposable physical cluster.
            with lab.restored() as restored:
                sp,tp=lab.ports;t,k,_,kind=case
                request=dict(source=lab.conn(sp),target=lab.conn(tp),owner=lab.conn(tp,True),nonce=lab.nonce,
                             schema=SCHEMA,table=t,column="id",constraint=k,kind=kind)
                output=h.cmd([str(h.DOTNET),str(h.PG_CHECK_OBSERVER_HARNESS),"--cluster-missing-key-rollback-lab"],
                             input=json.dumps(request)+"\n",timeout=200)
                for line in output.splitlines():
                    if not line.startswith("PASS "):
                        h.check(False,"typed rollback output must contain verified PASS lines only")
                    h.check(True,kind+": "+line.removeprefix("PASS "))
                h.check(len(output.splitlines())==5,kind+": all five actual typed driver assertions")
                h.check(lab.snapshot(src)==before_src and lab.snapshot(dst)==before_dst,kind+": independent native source and target unchanged")
                h.check(lab.public(src)==public_src and lab.public(dst)==public_dst,kind+": unrelated public data and catalog intact")
    print(f"Missing clustered key typed rollback: {h.N} checks",flush=True)
if __name__=="__main__":main()
