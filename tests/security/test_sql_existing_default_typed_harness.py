"""Offline control-flow check only; no SQL, services, or typed engine proof."""
import unittest
import hashlib
import sql_existing_default_typed as gate


class FakeLab:
    def __init__(self, selectable=True, incomplete=False):
        self.checks=0
        self.selectable=selectable
        self.incomplete=incomplete
        self.states={"src":{"literal":2,"id":101},"dst":{"literal":1,"id":201}}
        self.driver_calls=0

    def check(self, ok, label):
        if not ok: raise AssertionError(label)
        self.checks+=1

    def sql(self, engine, node, statement, query=False):
        assert engine=="SqlServer"
        state=self.states[node]
        if statement.startswith("\nSET NOCOUNT ON;\nIF CONVERT"):return ""
        if statement.startswith("CREATE TABLE dbo.bg_df_typed_lab") or statement=="GRANT ALTER TO dbcmp_writer;":return ""
        if statement==gate.TABLE_STATE:return "700|created|1|dbo|NULL|1|n|127|127|8|19|0|1|0|0"
        if statement==gate.DEFAULT_STATE:return f"{state['id']}|created|DF_bg_df_gate|(({state['literal']}))|700|1|0"
        if statement==gate.ROWS:return "2|1|1"
        if statement==gate.OTHER_CATALOG:return "A"*64
        if "SELECT n FROM dbo.bg_df_sentinel" in statement:return "77"
        if "INSERT dbo.bg_df_gate DEFAULT VALUES" in statement:return "1"
        raise AssertionError("Unexpected fixture SQL request")

    def api_type(self,url):
        lab=self
        class Api:
            def connect(self,engine,src,dst):lab.check(True,"connect")
            def compare(self,mode):lab.check(True,"comparison accepted");lab.check(True,"comparison complete")
            def req(self,path,body=None):
                if path.startswith("ddl/page?"):
                    changed=lab.states["src"]["literal"]!=lab.states["dst"]["literal"]
                    return 200,{"rows":[{"row":{"key":{"name":"DF_bg_df_gate"},"state":"Different" if changed else "Equal",
                        "selectable":lab.selectable if changed else False,"differenceId":"id" if changed else None}}]}
                if path=="preview" and body is not None:return 202,{}
                commands="ALTER TABLE [dbo].[bg_df_gate] DROP CONSTRAINT [DF_bg_df_gate];\nALTER TABLE [dbo].[bg_df_gate] ADD CONSTRAINT [DF_bg_df_gate] DEFAULT (2) FOR [n];"
                script="THROW 50000, 'Application-only review: use the approved Bluegate transaction', 1;\n"+commands
                if path=="review":return 200,{"eligible":True,"planHash":"p","ddl":{"sql":commands,"existingDefault":{"sqlSha256":hashlib.sha256(commands.encode()).hexdigest()}}}
                if path=="preview":return 200,{"planSha256":"p","script":script,"scriptSha256":hashlib.sha256(script.encode()).hexdigest()}
                raise AssertionError("Unexpected API request")
            def wait(self):return {"state":"complete","hasPreview":True}
            def close(self):lab.check(True,"session closed")
        return Api()

    def driver(self, nonce):
        assert len(nonce)==48 and all(x in "0123456789abcdef" for x in nonce)
        self.driver_calls+=1
        self.states["dst"]={"literal":2,"id":202}
        labels=gate.EXPECTED_DRIVER[:-1] if self.incomplete else gate.EXPECTED_DRIVER
        return "\n".join("PASS typed-default "+x for x in labels)

    def run(self):
        gate.run(api_url="test",api_type=self.api_type,src="src",dst="dst",source_connection="source",
                 target_connection="target",dbcmd=self.sql,check=self.check,driver=self.driver)


class TypedHarnessControlTest(unittest.TestCase):
    def test_exact_27_checks_plus_three_general_lab_checks(self):
        lab=FakeLab(); lab.run(); self.assertEqual(lab.checks,27); self.assertEqual(lab.driver_calls,1)

    def test_blocked_narrow_product_refuses_to_launch_driver(self):
        lab=FakeLab(selectable=False)
        with self.assertRaisesRegex(AssertionError,"selectable"):lab.run()
        self.assertEqual(lab.driver_calls,0)

    def test_missing_driver_evidence_is_not_success(self):
        lab=FakeLab(incomplete=True)
        with self.assertRaisesRegex(AssertionError,"exact ordered evidence"):lab.run()


if __name__=="__main__":unittest.main()
