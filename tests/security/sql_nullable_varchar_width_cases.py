"""Finite representative native byte-width cases (no arbitrary SQL inputs)."""
import os,hashlib
WIDTHS={"1-2":(1,2),"1-8000":(1,8000),"12-48":(12,48),"128-512":(128,512),"7999-8000":(7999,8000),"10-40":(10,40)}
CASE=os.environ.get("BLUEGATE_VARCHAR_WIDTH_CASE")
assert CASE in WIDTHS
NARROW,WIDE=WIDTHS[CASE]
DDL=f"ALTER TABLE [dbo].[bg_widen_nullable] ALTER COLUMN [n] varchar({WIDE}) COLLATE SQL_Latin1_General_CP1_CI_AS NULL;"
# Native independent length + SHA256 of full bytes avoids sqlcmd display truncation.
ROWS="SELECT CASE WHEN n IS NULL THEN '(NULL)' ELSE CONCAT('V',DATALENGTH(n),':',CONVERT(varchar(64),HASHBYTES('SHA2_256',CONVERT(varbinary(8000),n)),2)) END FROM dbo.bg_widen_nullable"
TRAIL="a " if NARROW>=2 else " "
VALUES=f"(NULL),(''),('a'),('a'),('{TRAIL}'),(REPLICATE('x',{NARROW}))"
EXPECTED=sorted(["(NULL)"]+[f"V{len(v)}:{hashlib.sha256(v).hexdigest().upper()}" for v in (b"",b"a",b"a",TRAIL.encode('ascii'),b"x"*NARROW)])
