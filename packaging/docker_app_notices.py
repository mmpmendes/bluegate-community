#!/usr/bin/env python3
"""Create application notices from an actual framework-dependent linux-x64 RID
publish. Does not build/distribute a binary and never consults the Internet.
The final image independently proves that the inventory matches /app assets.
"""
import argparse
import json
from pathlib import Path
import shutil
import tempfile
from third_party import collect

ROOT = Path(__file__).resolve().parents[1]

def forbidden(value):
    value=value.lower()
    return any(x in value for x in ("dacfx","microsoft.sqlserver.dac","sqlserver.types","nativeinterop","microsoft.identity.client","msal","sqlclient.sni","sni.runtime","azure.identity"))

def main():
    p=argparse.ArgumentParser(description=__doc__)
    p.add_argument("--publish",type=Path,required=True)
    p.add_argument("--output",type=Path,required=True)
    p.add_argument("--dotnet",default="dotnet")
    a=p.parse_args()
    publish=a.publish.resolve()
    d=json.loads((publish/"DbCompare.Web.deps.json").read_text())
    assert d["runtimeTarget"]["name"].endswith("/linux-x64"),"Expected genuine linux-x64 RID output"
    assert not any(forbidden(k) for k in d["libraries"]),"Forbidden dependency"
    assert not any(forbidden(x.name) for x in publish.rglob("*") if x.is_file()),"Forbidden asset"
    # Target is only a textual notice bundle. Temporary copy provides the Web
    # directory layout expected by the shared package inventory generator.
    if a.output.exists():raise SystemExit("Use an empty/new notice output path")
    a.output.parent.mkdir(parents=True,exist_ok=True)
    with tempfile.TemporaryDirectory(dir=a.output.parent,prefix="catalog-notices-") as td:
        stage=Path(td)
        shutil.copytree(publish,stage/"web")
        collect(stage,a.dotnet,components=("web",),upstream_folder=ROOT/"packaging/docker-upstream",profile="docker-linux-x64-catalog-only",include_sdk_notices=False)
        inventory=json.loads((stage/"THIRD-PARTY/INVENTORY.json").read_text())
        assert not inventory["redistributionHold"],"Known restrictive app package present"
        shutil.copytree(stage/"THIRD-PARTY",a.output)
        print("Verified textual application notices",inventory["packageCount"],"RID dependencies; own code 0BSD; distribution clearance remains pending third-party/base review and authorization.")
if __name__=="__main__":
    main()
