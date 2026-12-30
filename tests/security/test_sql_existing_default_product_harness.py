"""Offline control-flow only; no engines, SQL, approval or mutation proof."""
import contextlib
import hashlib
import unittest
import sql_existing_default_product as gate


class FakeLab:
    def __init__(self):
        self.checks=0;self.versions={"src":[2,101],"dst":[1,201]};self.acl=False;self.low=False;self.variant=False;self.locked=False
        self.reviewed=None;self.preview_blocked=False;self.applies=0;self.commits=0

    def check(self,ok,label):
        if not ok: raise AssertionError(label)
        self.checks+=1

    def sql(self,engine,node,statement,query=False):
        assert engine=="SqlServer";v=self.versions[node]
        if statement.startswith("\nSET NOCOUNT ON;\nIF CONVERT"):return ""
        if statement==gate.TABLE_STATE:return "700|created|1|dbo|NULL|1|n|127|127|8|19|0|1|0|0"
        if statement==gate.DEFAULT_STATE:return f"{v[1]}|created|DF_bg_df_gate|(({v[0]}))|700|1|0"
        if statement==gate.ROWS:return "2|1|1"
        if statement==gate.OTHER_CATALOG:return "ACL" if self.acl and node=="dst" else "catalog"
        if "SELECT n FROM dbo.bg_df_sentinel" in statement:return "77"
        if statement=="GRANT ALTER TO dbcmp_writer;":return ""
        if statement=="GRANT SELECT ON dbo.bg_df_gate TO dbcmp_lowreader;":self.acl=True;return ""
        if statement=="REVOKE SELECT ON dbo.bg_df_gate FROM dbcmp_lowreader;":self.acl=False;return ""
        if "DROP CONSTRAINT DF_bg_df_gate" in statement:
            v[1]+=1;v[0]=next(n for n in (1,2,3,2147483647) if f"DEFAULT ({n})" in statement);return ""
        if "INSERT dbo.bg_df_gate DEFAULT VALUES" in statement:return "1"
        if "CREATE TABLE dbo.bg_df_variant" in statement:self.variant=True;return ""
        raise AssertionError("Unexpected SQL request")

    def api_type(self,url):
        lab=self
        class Api:
            def connect(self,engine,src,dst):lab.low=dst=="low";lab.check(True,"connect")
            def compare(self,mode):lab.check(True,"compare accepted");lab.check(True,"compare complete")
            def req(self,path,body=None):
                if path.startswith("ddl/page?"):
                    variant="DF_bg_df_variant" in path;changed=variant or lab.versions["src"][0]!=lab.versions["dst"][0]
                    return 200,{"rows":[{"row":{"key":{"name":"DF_bg_df_variant" if variant else "DF_bg_df_gate"},
                        "state":"Different" if changed else "Equal","selectable":changed and not(lab.low or lab.acl or variant),"differenceId":"id" if changed else None}}]}
                if path=="preview" and body is not None:lab.preview_blocked=True;return 202,{}
                if path=="apply" and body is not None:return 409,{"code":"confirmation_required"}
                if path=="preview":return 200,lab.plan
                raise AssertionError(path)
            def wait(self):return {"state":"blocked","hasPreview":False} if lab.preview_blocked else {"state":"complete","hasPreview":True}
            def review(self,mode,selected,destructive=False):
                lab.check(True,"preview accepted");lab.check(True,"preview completed")
                lab.reviewed=(tuple(lab.versions["src"]),tuple(lab.versions["dst"]),lab.acl)
                literal=lab.versions["src"][0];commands="ALTER TABLE [dbo].[bg_df_gate] DROP CONSTRAINT [DF_bg_df_gate];\n"+f"ALTER TABLE [dbo].[bg_df_gate] ADD CONSTRAINT [DF_bg_df_gate] DEFAULT ({literal}) FOR [n];"
                script="-- digest\nTHROW 50000, 'Application-only review: use the approved Bluegate transaction', 1;\n"+commands
                lab.plan={"script":script,"scriptSha256":hashlib.sha256(script.encode()).hexdigest(),"planSha256":"plan","included":["id"],"addedDependencies":[]}
                return {"revisionId":"rev","reviewHash":"revhash","planHash":"plan","confirmation":"APLICAR dbcmp","eligible":True,"ddl":{"sql":commands,"existingDefault":{"reviewSha256":"digest","sqlSha256":hashlib.sha256(commands.encode()).hexdigest()}}}
            def apply(self,r,writer,expected):
                lab.applies+=1;code="ok";state="committed"
                if writer=="low_writer":state,code="rejected","locks:ddl_trigger_visibility"
                elif lab.reviewed!=(tuple(lab.versions["src"]),tuple(lab.versions["dst"]),lab.acl):state,code="rejected","stale_plan"
                elif lab.locked:state,code="rejected","locks:sql_1222"
                else:lab.versions["dst"]=[lab.versions["src"][0],lab.versions["dst"][1]+1];lab.commits+=1
                lab.check(True,"apply accepted");lab.check(state==expected,"apply terminal "+expected);return {"state":state,"code":code}
            def assert_consumed(self,r,writer):lab.check(True,"consumed revision cannot be submitted again")
            def close(self):lab.check(True,"close")
        return Api()

    @contextlib.contextmanager
    def actor(self,node):
        lab=self
        class Actor:
            def send(self,s):lab.locked="BEGIN TRANSACTION" in s
            def until(self,marker):assert (lab.locked and marker=="bg_default_lock_ready") or (not lab.locked and marker=="bg_default_lock_released")
        try:yield Actor()
        finally:self.locked=False

    def run(self):
        gate.run(api_url="test",api_type=self.api_type,src="src",dst="dst",source_connection="source",target_connection="target",
                 writer_connection="writer",low_writer_connection="low_writer",low_reader_connection="low",dbcmd=self.sql,check=self.check,actor=self.actor,browser=lambda:self.check(True,"browser review without approval"))


class ProductHarnessControlTest(unittest.TestCase):
    def test_control_flow_commits_only_two_positive_fixture_attempts(self):
        lab=FakeLab();lab.run();self.assertEqual(lab.commits,2);self.assertEqual(lab.applies,7)
        self.assertEqual(lab.checks,113)


if __name__=="__main__":unittest.main()
