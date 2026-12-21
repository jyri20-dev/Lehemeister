import importlib.util, json, sys, tempfile, unittest
from pathlib import Path
from PIL import Image
sys.path.insert(0,str(Path(__file__).resolve().parents[2]/'tools'/'drawing_import'))
import worker

class ContractTests(unittest.TestCase):
    def setUp(self):
        self.assertTrue(hasattr(worker,'dispatch'),'v2 dispatcher is missing')
        self.tmp=tempfile.TemporaryDirectory(); self.addCleanup(self.tmp.cleanup); self.root=Path(self.tmp.name)
        self.input=self.root/'input.png'; Image.new('RGB',(80,60),'white').save(self.input)
        self.req={'version':2,'operation':'document.inspect','request_id':'req','source_id':'source','input_path':str(self.input),'page_number':1}

    def test_strict_request_rejects_missing_bad_version_unknown_operation_nonfinite(self):
        for update,code in [({'version':1},'PROTOCOL_VERSION'),({'operation':'wat'},'UNKNOWN_OPERATION'),({'page_number':True},'INVALID_REQUEST'),({'page_number':0},'INVALID_REQUEST'),({'request_id':''},'INVALID_REQUEST'),({'input_path':123},'INVALID_REQUEST')]:
            result=worker.dispatch(dict(self.req,**update),self.root/'out')
            self.assertFalse(result['ok']); self.assertEqual(result['error']['code'],code)
            self.assertEqual(result['request_id'],self.req['request_id'] if 'request_id' not in update else update['request_id'])

    def test_wire_page_and_source_unchanged(self):
        before=self.input.read_bytes(); response=worker.dispatch(self.req,self.root/'out')
        self.assertTrue(response['ok'],response)
        self.assertEqual(response['version'],2); page=response['page']
        self.assertEqual(page['source_unit'],'image_pixel')
        self.assertEqual(page['bounds'],{'x0':0,'y0':0,'x1':80,'y1':60})
        self.assertFalse(Path(page['preview_path']).is_absolute())
        self.assertTrue((self.root/'out'/page['preview_path']).exists())
        self.assertEqual(self.input.read_bytes(),before)

    def test_v1_missing_operation_still_uses_original_process(self):
        from PIL import ImageDraw
        image=Image.open(self.input); ImageDraw.Draw(image).rectangle((10,10,50,40),fill='black'); image.save(self.input)
        result=worker.dispatch({'input':str(self.input)},self.root/'legacy')
        self.assertEqual(result['version'],1); self.assertEqual(len(result['contours']),1)

    def test_cli_atomic_response_and_isolated_import(self):
        import subprocess
        request=self.root/'request.json'; response=self.root/'response.json'; request.write_text(json.dumps(self.req))
        result=subprocess.run([sys.executable,'-I',str(Path(worker.__file__)),str(request),str(response)],capture_output=True)
        self.assertEqual(result.returncode,0,result.stderr)
        self.assertTrue(json.loads(response.read_text())['ok'])
        self.assertEqual(list(self.root.glob('*.tmp')),[])

    def test_analyze_correlates_exact_long_revision_and_rejects_bad_threshold(self):
        import hashlib
        req=dict(self.req,operation='document.analyze',part_id='p',revision=9223372036854775807,
                 source_sha256=hashlib.sha256(self.input.read_bytes()).hexdigest(),
                 work_area={'x0':10,'y0':10,'x1':50,'y1':40},seed_point={'x':20,'y':20},
                 mode='trace',threshold_mode='manual',threshold=128,simplification_source_units=.1)
        response=worker.dispatch(req,self.root/'out'); self.assertTrue(response['ok'],response)
        for container in (response,response['result'],response['result']['tile']):
            for field in ('request_id','source_id','part_id','revision','source_sha256'):
                self.assertEqual(container[field],req[field])
        for field,value in [('threshold',None),('threshold',256),('threshold',True),('revision',-1),('mode','random'),('simplification_source_units',float('nan'))]:
            result=worker.dispatch(dict(req,**{field:value}),self.root/'bad')
            self.assertEqual(result['error']['code'],'INVALID_REQUEST')

    def test_cli_never_overwrites_source_with_response(self):
        import subprocess
        request=self.root/'request.json'; request.write_text(json.dumps(self.req)); before=self.input.read_bytes()
        result=subprocess.run([sys.executable,'-I',str(Path(worker.__file__)),str(request),str(self.input)],capture_output=True)
        self.assertNotEqual(result.returncode,0)
        self.assertEqual(self.input.read_bytes(),before)

    def test_invalid_correlation_is_not_reflected_as_invalid_json(self):
        response=worker.dispatch(dict(self.req,request_id=float('nan')),self.root/'out')
        self.assertEqual(response['error']['code'],'INVALID_REQUEST')
        self.assertIsNone(response['request_id'])
        json.dumps(response,allow_nan=False)

if __name__=='__main__': unittest.main()
