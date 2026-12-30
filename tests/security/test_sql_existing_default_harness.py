"""Offline harness-control tests. They do not execute SQL or start services."""
import unittest
import hashlib
import sql_existing_default as gate


class FakeLab:
    def __init__(self, selectable=True):
        self.checks=0
        self.selectable=selectable
        self.source={"literal":2,"id":101,"version":0}
        self.target={"literal":1,"id":201,"version":0}
        self.admin_mutations=0
        self.compared_version=None
        self.connected_low=False
        self.preview_reason=None

    def check(self,ok,message):
        if not ok: raise AssertionError(message)
        self.checks+=1

    def sql(self,engine,node,statement,query=False):
        assert engine=="SqlServer"
        state=self.source if node=="src" else self.target
        if statement.startswith("\nSET NOCOUNT ON;\nIF CONVERT"):
            return ""
        if "SERVERPROPERTY('ProductMajorVersion')" in statement: return "16"
        if statement==gate.TABLE_STATE: return "700|created|1|dbo|NULL|1|n|127|127|8|19|0|1|0|0"
        if statement==gate.DEFAULT_STATE:
            return f"{state['id']}|created|DF_bg_df_gate|(({state['literal']}))|700|1|0"
        if statement==gate.ROWS: return "2|1|1"
        if statement==gate.OTHER_CATALOG: return "A"*64
        if "SELECT n FROM dbo.bg_df_sentinel" in statement: return "77"
        if "injected fixture failure" in statement: return "51007"
        if "INSERT dbo.bg_df_gate DEFAULT VALUES" in statement: return "1"
        if "DROP CONSTRAINT DF_bg_df_gate" in statement:
            self.admin_mutations+=1;state["id"]+=1;state["version"]+=1
            state["literal"]=3 if "DEFAULT (3)" in statement else 1 if "DEFAULT (1)" in statement else 2
            return ""
        raise AssertionError("Unexpected SQL request")

    def api_type(self,url):
        lab=self
        class Api:
            def connect(self,engine,src,dst):
                lab.connected_low=dst=="low";lab.check(True,"connect")
            def compare(self,mode):
                lab.compared_version=lab.target["version"];lab.check(True,"compare accepted");lab.check(True,"compare completed")
            def req(self,path,body=None):
                if path.startswith("ddl/page?"):
                    return 200,{"rows":[{"row":{"key":{"name":"DF_bg_df_gate"},"state":"Different","selectable":lab.selectable and not lab.connected_low,"differenceId":"fixture-id","unsupportedReason":"blocked"}}]}
                if path=="preview" and body is not None:
                    lab.preview_reason="stale_comparison" if lab.compared_version!=lab.target["version"] else "unsupported_difference" if lab.connected_low else None
                    return 202,{}
                commands="ALTER TABLE [dbo].[bg_df_gate] DROP CONSTRAINT [DF_bg_df_gate];\nALTER TABLE [dbo].[bg_df_gate] ADD CONSTRAINT [DF_bg_df_gate] DEFAULT (2) FOR [n];"
                script="THROW 50000, 'Application-only review: use the approved Bluegate transaction', 1;\n"+commands
                if path=="review":return 200,{"eligible":True,"planHash":"p","ddl":{"sql":commands,"existingDefault":{"sqlSha256":hashlib.sha256(commands.encode()).hexdigest()}}}
                if path=="preview" and body is None:return 200,{"planSha256":"p","script":script,"scriptSha256":hashlib.sha256(script.encode()).hexdigest()}
                raise AssertionError(path)
            def wait(self): return {"state":"blocked","message":lab.preview_reason,"hasPreview":False} if lab.preview_reason else {"state":"complete","hasPreview":True}
            def close(self): lab.check(True,"close")
        return Api()

    def run(self):
        gate.run(api_url="http://fixture.invalid",api_type=self.api_type,src="src",dst="dst",source_connection="source",
                 target_connection="target",low_reader_connection="low",dbcmd=self.sql,check=self.check)


class OfflineHarnessTest(unittest.TestCase):
    def test_synthetic_control_flow_has_exact_26_fixture_checks(self):
        lab=FakeLab();lab.run();self.assertEqual(lab.checks,26);self.assertEqual(lab.admin_mutations,3)

    def test_accidentally_blocked_narrow_product_stops_before_admin_mutation(self):
        lab=FakeLab(selectable=False)
        with self.assertRaisesRegex(AssertionError,"selectable"):lab.run()
        self.assertEqual(lab.admin_mutations,0)


if __name__=="__main__": unittest.main()
