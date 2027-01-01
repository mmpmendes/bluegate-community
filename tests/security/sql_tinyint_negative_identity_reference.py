#!/usr/bin/env python3
"""Observe native SQL tinyint IDENTITY with descending increment, no product change."""
import hashlib
import json
import os
from pathlib import Path
import re
import subprocess
import tempfile
from table_compound_variable_native import TableLab, ROOT, inventory, OWNER

SELECTOR='BLUEGATE_SQL_TINYINT_NEGATIVE_IDENTITY_REFERENCE_ONLY'

def main():
    if not __debug__ or os.environ.get('BLUEGATE_LAB_TERMS_ACCEPTED')!='1' or {k for k,v in os.environ.items() if k.startswith('BLUEGATE_') and k.endswith('_ONLY') and v=='1'}!={SELECTOR}:raise SystemExit('Explicit isolated native selector required')
    assert not subprocess.check_output(['docker','ps','-q'],text=True).strip()
    import run as h
    h.cmd(['docker','image','inspect',h.SQL_IMAGE]);before=inventory(h);lab=TableLab(h,'SqlServer');node=lab.names[0];network=False
    result={}
    try:
        h.cmd(['docker','network','create','--label',h.LABEL,h.NETS[0]]);network=True
        actual,_=h.launch('SqlServer','src');assert actual==node;lab.initialize(node,True)
        baseline=lab.state(node)
        birth='CREATE TABLE dbo.bg_tiny_desc(id tinyint IDENTITY(255,-1) NOT NULL,n int NULL);\nGO\n'
        query="""SELECT TYPE_NAME(system_type_id),CONVERT(varchar(40),seed_value),CONVERT(varchar(40),increment_value),SQL_VARIANT_PROPERTY(seed_value,'BaseType'),SQL_VARIANT_PROPERTY(increment_value,'BaseType') FROM sys.identity_columns WHERE object_id=OBJECT_ID(N'dbo.bg_tiny_desc');
INSERT dbo.bg_tiny_desc OUTPUT inserted.id DEFAULT VALUES;
INSERT dbo.bg_tiny_desc OUTPUT inserted.id DEFAULT VALUES;
GO
"""
        try:
            observed=lab.tx(node,birth+query,'ROLLBACK')
        except RuntimeError as e:
            # Only native declaration-conversion/identity errors count as this
            # reference being rejected; connectivity or unrelated failures do not.
            safe=str(e)
            matches=re.findall(r'Msg (\d+),',safe)
            assert matches and ('overflow' in safe.lower() or 'identity' in safe.lower()),safe[:300]
            result={'state':'native_rejected','sqlErrorNumbers':sorted(set(matches))}
        else:
            lines=[x.strip().split() for x in observed.splitlines() if x.strip()]
            assert len(lines)==3 and lines[0][:3]==['tinyint','255','-1'] and lines[1:]==[['255'],['254']],lines
            result={'state':'native_accepted','declaration':lines[0],'firstTwo':lines[1:]}
        h.check(lab.state(node)==baseline,'native tinyint descending probe exact rollback/absence and sentinel unchanged')
    finally:
        h.cleanup_container(node)
        if network:
            assert h.cmd(['docker','network','inspect',h.NETS[0],'--format','{{index .Labels "bluegate.security"}}'])==h.LAB
            h.cmd(['docker','network','rm',h.NETS[0]])
        clean=inventory(h)==before;h.check(clean,'native tinyint exact Docker inventory restored')
    assert result
    result.update(inventoryUnchanged=clean,fixtureSha256=hashlib.sha256(Path(__file__).read_bytes()).hexdigest(),scope='native only, not product declaration admission')
    path=Path(tempfile.mkdtemp(prefix='tinyint-desc-native.',dir=ROOT.parent))/'receipt.json';path.write_text(json.dumps(result,indent=2)+'\n');print(result,'Receipt:',path,flush=True)
if __name__=='__main__':main()
