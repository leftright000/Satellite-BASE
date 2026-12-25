from pathlib import Path
import tempfile
import unittest
import st_sdk as sdk

class Tests(unittest.TestCase):
    def setUp(self):
        self.temp=tempfile.TemporaryDirectory()
        self.addCleanup(self.temp.cleanup)
        self.root=Path(self.temp.name)
        self.a=self.root/'Assets'
        self.pack='orbital_demo'
    def add(self,key='mortar',**kw):
        return sdk.create(self.root,key,self.pack,key.title(),'Studio',**kw)
    def test_airframe_layout(self):
        self.add('fighter',options={'EngineCount':3,'EngineSpacing':74,'JointStrength':1.4,'WingMassFraction':.12})
        f=next(self.a.rglob('*.prefab'))
        d=sdk.read(f)
        part=sdk.component(d,'AircraftDamageSystem')
        self.assertEqual(part['EngineCount'],3)
        self.assertEqual(part['JointStrength'],1.4)
        self.assertFalse(sdk.audit([self.root])['errors'])
        for k,v in [('EngineCount',5),('EngineCount',1.25),('WingMassFraction',.6),('TailArm',-8)]:
            with self.assertRaises(ValueError):sdk.value(k,v)
    def test_create_all(self):
        for k in sdk.TEMPLATES:self.add(k)
        report=sdk.audit([self.root])
        self.assertEqual(report['cards'],13)
        self.assertEqual(report['errors'],[])
        self.assertFalse(list(self.a.rglob('*.csx')))
        self.assertNotIn('WorkshopId',sdk.read(self.root/(self.pack+'.sbproj'))['Metadata'])
    def test_reject_duplicate_and_untrusted_paths(self):
        self.add()
        old={p:p.read_bytes() for p in self.a.rglob('*') if p.is_file()}
        for kw in [{},{'item':'../outside'},{'item':'other','swaps':{0:'../evil.vmdl'}},{'item':'other','options':{'ServiceTime':'0'}}]:
            with self.assertRaises(ValueError):self.add(**kw)
        self.assertEqual(old,{p:p.read_bytes() for p in self.a.rglob('*') if p.is_file()})
    def test_model_and_no_id_reuse(self):
        test=self.a/'orbital_demo'/'alternate.vmdl'
        test.parent.mkdir(parents=True)
        test.write_text('fixture')
        self.add(swaps={0:'orbital_demo/alternate.vmdl'},options={'ServiceTime':4.5})
        self.add(item='mortar_two')
        seen=set()
        for p in self.a.rglob('*.prefab'):
            d=sdk.read(p)
            ids={k['__guid'] for k in sdk.walk(d) if '__guid' in k}
            self.assertFalse(ids.intersection(seen));seen.update(ids)
        self.assertEqual(sdk.audit([self.root])['errors'],[])
        test.unlink()
        self.assertTrue(any('alternate.vmdl' in m for m in sdk.audit([self.root])['errors']))
    def test_broken(self):
        self.add()
        f=next(self.a.rglob('*.prefab'))
        d=sdk.read(f)
        sdk.component(d,'SatelliteGroundWeapon')['Cradle']['go']='missing'
        sdk.write(f,d)
        self.assertTrue(any('dangling' in m for m in sdk.audit([self.root])['errors']))
        f=next(self.a.rglob('*.json'))
        d=sdk.read(f);d['Api']='2.0';sdk.write(f,d)
        self.assertTrue(any('API' in m for m in sdk.audit([self.root])['errors']))
    def test_foreign_catalog_and_nested_assets(self):
        catalog=self.a/'data/st_base/other_pack.json'
        catalog.parent.mkdir(parents=True)
        catalog.write_bytes(b'{}')
        with self.assertRaises(ValueError):sdk.create(self.root,'mortar','other_pack','Mortar','Studio')
        self.assertEqual(catalog.read_bytes(),b'{}')
        (self.root/'host.sbproj').write_bytes(b'{}')
        with self.assertRaises(ValueError):sdk.create(self.a/'nested','mortar',self.pack,'Mortar','Studio')
        self.assertFalse((self.a/'nested').exists())
    def test_ui(self):
        import creator
        w=creator.tk.Tk(); w.withdraw()
        try:
            app=creator.Creator(w)
            for k in sdk.TEMPLATES:
                app.fields['Template'].set(k);app.load();w.update()
                self.assertGreater(len(app.mesh.get_children()),0)
                self.assertGreater(len(app.settings.get_children()),0)
        finally:w.destroy()

if __name__=='__main__':unittest.main(verbosity=2)

