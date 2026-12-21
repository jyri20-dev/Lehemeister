import importlib.util, sys, tempfile, time, unittest
from pathlib import Path
from dataclasses import replace
from PIL import Image
sys.path.insert(0,str(Path(__file__).resolve().parents[2]/'tools'/'drawing_import'))

class ResourceTests(unittest.TestCase):
    def setUp(self):
        self.assertIsNotNone(importlib.util.find_spec('document_contracts'),'resource policy is missing')
        import document_contracts as c
        self.c=c; self.tmp=tempfile.TemporaryDirectory(); self.addCleanup(self.tmp.cleanup); self.root=Path(self.tmp.name)

    def test_roi_exact_pixel_limit_and_one_over_before_allocation(self):
        policy=self.c.ResourcePolicy()
        self.c.check_pixels(4096,4096,policy,'roi')
        with self.assertRaisesRegex(self.c.DocumentError,'ROI_PIXEL_LIMIT'): self.c.check_pixels(4096,4097,policy,'roi')
        # A separate count guard permits the exact limit and rejects literally one pixel over.
        self.c.check_count(16777216,policy.roi_pixels,'ROI_PIXEL_LIMIT')
        with self.assertRaisesRegex(self.c.DocumentError,'ROI_PIXEL_LIMIT'): self.c.check_count(16777217,policy.roi_pixels,'ROI_PIXEL_LIMIT')
        with self.assertRaisesRegex(self.c.DocumentError,'ROI_PIXEL_LIMIT'): self.c.check_pixels(16385,1,policy,'roi')

    def test_artifact_traversal_and_absolute_paths_rejected(self):
        for name in ('../outside.png','/outside.png','C:\\outside.png','a/../../outside.png'):
            with self.assertRaisesRegex(self.c.DocumentError,'ARTIFACT_PATH'): self.c.artifact_path(self.root,name)

    def test_deadline_and_cancellation(self):
        with self.assertRaisesRegex(self.c.DocumentError,'DEADLINE_EXCEEDED'): self.c.Deadline(time.monotonic()-1).check()
        with self.assertRaisesRegex(self.c.DocumentError,'CANCELLED'): self.c.Deadline(time.monotonic()+20,lambda:True).check()

    def test_input_and_decode_limits_precede_decode(self):
        from document_source import inspect_document
        path=self.root/'large.png'; Image.new('RGB',(30,20)).save(path)
        req={'version':2,'operation':'document.inspect','request_id':'r','source_id':'s','input_path':str(path),'page_number':1}
        for policy,code in [(replace(self.c.ResourcePolicy(),input_bytes=2),'INPUT_BYTE_LIMIT'),(replace(self.c.ResourcePolicy(),source_pixels=599),'SOURCE_PIXEL_LIMIT')]:
            with self.assertRaisesRegex(self.c.DocumentError,code): inspect_document(req,self.root/'out',policy=policy)
        self.assertFalse((self.root/'out').exists())

    def test_json_limit_and_nonfinite_values(self):
        for content,policy,code in [(b'{} ',replace(self.c.ResourcePolicy(),json_bytes=2),'JSON_BYTE_LIMIT'),(b'{"x": NaN}',self.c.ResourcePolicy(),'INVALID_JSON'),(b'{"x":1e999}',self.c.ResourcePolicy(),'INVALID_JSON'),(b'{"x":1,"x":2}',self.c.ResourcePolicy(),'INVALID_JSON')]:
            path=self.root/'request.json'; path.write_bytes(content)
            with self.assertRaisesRegex(self.c.DocumentError,code): self.c.read_request(path,policy)

if __name__=='__main__': unittest.main()
