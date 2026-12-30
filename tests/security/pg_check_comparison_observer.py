"""Native scoped CHECK observation, using only existing labelled disposable lab."""
ENGINE="PostgreSql"
COMMON="""
CREATE SCHEMA p0_check_observer;
CREATE TABLE p0_check_observer.le_case(id int CHECK(id<=1));
ALTER TABLE p0_check_observer.le_case RENAME CONSTRAINT le_case_id_check TO ck_le;
CREATE TABLE p0_check_observer.eq_case("Quoted id" int CONSTRAINT ck_eq CHECK("Quoted id"=1));
INSERT INTO p0_check_observer.le_case VALUES (0),(1),(NULL),(1);
INSERT INTO p0_check_observer.eq_case VALUES (1),(NULL),(1);
GRANT USAGE ON SCHEMA p0_check_observer TO dbcmp_reader;
GRANT SELECT ON ALL TABLES IN SCHEMA p0_check_observer TO dbcmp_reader;
"""
NEGATIVES="""
CREATE TABLE p0_check_observer.reverse_le(id int CONSTRAINT ck_reverse_le CHECK(1<=id));
CREATE TABLE p0_check_observer.reverse_eq(id int CONSTRAINT ck_reverse_eq CHECK(1=id));
CREATE FUNCTION p0_check_observer.synthetic_le(int,int) RETURNS boolean LANGUAGE sql IMMUTABLE STRICT AS 'SELECT $1 <= $2';
CREATE OPERATOR p0_check_observer.<= (LEFTARG=int, RIGHTARG=int, FUNCTION=p0_check_observer.synthetic_le);
CREATE TABLE p0_check_observer.custom_op(id int CONSTRAINT ck_custom_op CHECK(id OPERATOR(p0_check_observer.<=) 1));
CREATE TABLE p0_check_observer.expression(id int CONSTRAINT ck_expression CHECK(abs(id)<=1));
CREATE TABLE p0_check_observer.casted(id int CONSTRAINT ck_cast CHECK(id::bigint<=1));
CREATE TABLE p0_check_observer.big_type(id bigint CONSTRAINT ck_bigint CHECK(id<=1));
CREATE TABLE p0_check_observer.negative(id int CONSTRAINT ck_negative CHECK(id<=-1));
CREATE TABLE p0_check_observer.notvalid(id int);
ALTER TABLE p0_check_observer.notvalid ADD CONSTRAINT ck_notvalid CHECK(id<=1) NOT VALID;
CREATE TABLE p0_check_observer.noinherit(id int CONSTRAINT ck_noinherit CHECK(id<=1) NO INHERIT);
CREATE TABLE p0_check_observer.commented(id int CONSTRAINT ck_commented CHECK(id<=1));
COMMENT ON CONSTRAINT ck_commented ON p0_check_observer.commented IS 'synthetic comment';
GRANT SELECT ON ALL TABLES IN SCHEMA p0_check_observer TO dbcmp_reader;
"""
def run(*,src,dst,dbcmd,check,probe):
    def sql(side,text,query=False):return dbcmd(ENGINE,side,text,query=query)
    def snapshot(side):
        return (
            sql(side,"SELECT json_agg(id ORDER BY id NULLS FIRST)::text FROM p0_check_observer.le_case",True),
            sql(side,'SELECT json_agg("Quoted id" ORDER BY "Quoted id" NULLS FIRST)::text FROM p0_check_observer.eq_case',True),
            sql(side,"""SELECT json_agg(z ORDER BY z.oid)::text FROM (
              SELECT c.oid,c.conrelid,c.conname,c.convalidated,c.conbin::text AS tree,c.connoinherit,
                (SELECT json_agg(d ORDER BY d.classid,d.objid,d.objsubid,d.refclassid,d.refobjid,d.refobjsubid,d.deptype)
                 FROM pg_catalog.pg_depend d WHERE (d.classid='pg_catalog.pg_constraint'::regclass AND d.objid=c.oid)
                 OR (d.refclassid='pg_catalog.pg_constraint'::regclass AND d.refobjid=c.oid)) AS deps
              FROM pg_catalog.pg_constraint c JOIN pg_catalog.pg_namespace n ON n.oid=c.connamespace
              WHERE n.nspname='p0_check_observer') z""",True))
    for side in (src,dst):sql(side,COMMON)
    sql(src,NEGATIVES)
    before=(snapshot(src),snapshot(dst))
    check(all(x[0]=="[null, 0, 1, 1]" and x[1]=="[null, 1, 1]" for x in before),"CHECK observer baseline duplicate/NULL rows")
    def phase(name,expected,on_open=None):
        result=probe(name,on_open)
        labels=result.get("checks")
        check(isinstance(labels,list) and len(labels)==expected and len(set(labels))==expected and all(isinstance(x,str) for x in labels),"CHECK observer exact "+name+" driver assertion count")
        for label in labels:check(True,"CHECK observer "+label)
    phase("normal",23)
    check((snapshot(src),snapshot(dst))==before,"CHECK observer independent data and constraint catalog unchanged")
    def privilege():return sql(dst,"SELECT pg_catalog.has_table_privilege('dbcmp_reader','pg_catalog.pg_operator','SELECT')::text",True)
    check(privilege()=="true","CHECK observer administrative reader privilege baseline")
    def withhold():
        sql(dst,"REVOKE SELECT ON pg_catalog.pg_operator FROM PUBLIC,dbcmp_reader")
        check(privilege()=="false","CHECK observer administrative permission genuinely withdrawn")
    try:
        phase("permission",6,withhold)
    finally:
        sql(dst,"GRANT SELECT ON pg_catalog.pg_operator TO PUBLIC")
        check(privilege()=="true","CHECK observer synthetic privilege restored")
    check((snapshot(src),snapshot(dst))==before,"CHECK observer full selected rows and constraint catalog unchanged after refusal")
