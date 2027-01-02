import unittest
from pg_fill_native_attribute_revision import exact_fill_attribute_revision as exact
class AttributeRevisionTests(unittest.TestCase):
    def setUp(self):
        self.before={'notnull':False,'version':['pg_attver=1'],'attrXmin':'10','attrCtid':'(0,1)', 'defaultOid':123,'defXmin':'8','defCtid':'(0,2)','rawDefault':'{CONST ...}','missing':'{8}','hasMissing':True,'missingWire':'abc'}
        self.after=dict(self.before,notnull=True,attrXmin='11',attrCtid='(0,3)')
    def test_exact_observed_revision(self):self.assertTrue(exact(self.before,self.after))
    def test_wrong_selected_generation_or_direction_rejected(self):
        for k in ('notnull','attrXmin','attrCtid'):
            self.assertFalse(exact(self.before,dict(self.after,**{k:self.before[k]})))
    def test_exact_old_default_and_history_retained(self):
        for k,v in [('version',['pg_attver=2']),('defaultOid',124),('defXmin','9'),('defCtid','(0,9)'),('rawDefault','other'),('missing','{7}'),('hasMissing',False),('missingWire','bad')]:
            self.assertFalse(exact(self.before,dict(self.after,**{k:v})))
    def test_missing_evidence_rejected(self):
        del self.after['attrXmin'];self.assertFalse(exact(self.before,self.after))
if __name__=='__main__':unittest.main()
