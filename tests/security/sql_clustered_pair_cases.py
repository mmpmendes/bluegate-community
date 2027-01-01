# Closed finite fixture matrix; no external SQL strings or arbitrary identifiers.
from itertools import product
import os
CASES=tuple(f"{kind}-{order}-{a}{b}" for kind,order,a,b in product(("pk","uq"),("nm","mn"),("a","d"),("a","d")))
CASE=os.environ.get("BLUEGATE_CLUSTERED_PAIR_CASE")
assert CASE in CASES, "choose a known synthetic pair case"
kind,order,directions=CASE.split("-")
IS_PK=kind=="pk"
KEY_NAME="K_bg_cluster_pk_pair"
KEY_TYPE="PRIMARY KEY" if IS_PK else "UNIQUE"
COL_IDS={"n":1,"m":2}
KEYS=tuple((col,COL_IDS[col],direction=="d") for col,direction in zip(order,directions))
KEY_SQL=", ".join(f"[{c}] {'DESC' if d else 'ASC'}" for c,_,d in KEYS)
DIRECTIONS_SQL=", ".join("DESC" if d else "ASC" for _,_,d in KEYS)
DDL=f"ALTER TABLE [dbo].[bg_cluster_pk_pair] ADD CONSTRAINT [{KEY_NAME}] {KEY_TYPE} CLUSTERED ({KEY_SQL}) WITH (PAD_INDEX=OFF, IGNORE_DUP_KEY=OFF, STATISTICS_NORECOMPUTE=OFF, ALLOW_ROW_LOCKS=ON, ALLOW_PAGE_LOCKS=ON, OPTIMIZE_FOR_SEQUENTIAL_KEY=OFF) ON [PRIMARY];"
CLUSTERED="\n".join(f"1|1|{KEY_NAME}|{int(IS_PK)}|{int(not IS_PK)}|1|{'PK' if IS_PK else 'UQ'}|0|PRIMARY|{i}|{colid}|{int(desc)}|0|0|0|1|1|0|0|0|0" for i,(_,colid,desc) in enumerate(KEYS,1))
# Native SQL Server 2022 statistics rows use physical table ordinal in
# this shape, independently of the index's key order (verified separately).
PK_STATS="|".join(f"1:{KEY_NAME}:0:0:0:{colid}:{colid}:{col}" for col,colid in COL_IDS.items())
