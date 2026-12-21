import hashlib, importlib.util, sys, tempfile, unittest
from pathlib import Path
from dataclasses import replace
from PIL import Image, ImageDraw
sys.path.insert(0,str(Path(__file__).resolve().parents[2]/'tools'/'drawing_import'))
from document_contracts import ResourcePolicy, Deadline, DocumentError


class MeasurementTests(unittest.TestCase):
    def setUp(self):
        self.assertIsNotNone(importlib.util.find_spec('document_measurements'),'reference primitive extraction API is missing')
        import document_measurements
        self.m=document_measurements

    def drawing(self, width=1, arrows=True):
        image=Image.new('L',(240,160),255); d=ImageDraw.Draw(image)
        d.line((30,60,200,60),fill=0,width=width)
        d.line((30,40,30,100),fill=0,width=width)
        d.line((200,40,200,100),fill=0,width=width)
        d.line((50,130,180,130),fill=0,width=width)
        if arrows:
            d.line((40,50,30,60,40,70),fill=0,width=width)
            d.line((190,50,200,60,190,70),fill=0,width=width)
        return image

    def extract(self,image,**context):
        return self.m.extract_reference_primitives({'image':image,**context},
            [2,0,0,2,10,20],ResourcePolicy(),Deadline.after(30))

    def test_arrows_extensions_and_plain_cutting_stroke_remain_candidates(self):
        refs=self.extract(self.drawing(),native_to_source=[2,0,0,2,0,0],raster_placement_id='r0')
        self.assertTrue(any(r['kind']=='arrow_tip' for r in refs))
        self.assertTrue(any(r['kind']=='extension' for r in refs))
        self.assertTrue(any(r['kind']=='stroke' and all(p['y']==281 for p in r['points']) for r in refs))
        self.assertTrue(all(r['origin']=='raster_trace' and r['raster_placement_id']=='r0' for r in refs))
        self.assertTrue(all(r['start_uncertainty_px']>=1 and r['end_uncertainty_px']>=1 for r in refs))
        plain=[r for r in refs if r['kind']=='stroke' and all(p['y']==281 for p in r['points'])]
        self.assertTrue(all(r['start_uncertainty_px']<=1 and r['end_uncertainty_px']<=1 for r in plain))
        self.assertTrue(all(r['visibility_verified'] for r in refs))
        self.assertTrue(all(r['start_uncertainty_px']<=1 for r in refs if r['kind'] in ('arrow_tip','extension')))

    def test_missing_arrows_do_not_invent_dimension_association(self):
        refs=self.extract(self.drawing(arrows=False))
        self.assertTrue(refs)
        self.assertTrue(all(r['kind']=='stroke' for r in refs))
        self.assertTrue(all(r['start_uncertainty_px'] is None and r['raster_placement_id'] is None for r in refs))

    def test_thicker_line_increases_endpoint_uncertainty(self):
        thin=self.extract(self.drawing(1),native_to_source=[2,0,0,2,0,0],raster_placement_id='r')
        thick=self.extract(self.drawing(5),native_to_source=[2,0,0,2,0,0],raster_placement_id='r')
        select=lambda refs: max(r['start_uncertainty_px'] for r in refs if all(p['y']>260 for p in r['points']))
        self.assertGreater(select(thick),select(thin))

    def test_diagonal_thickness_is_not_assumed_one_pixel(self):
        values=[]
        for width in (1,5):
            image=Image.new('L',(80,80),255)
            ImageDraw.Draw(image).line((20,20,40,40),fill=0,width=width)
            refs=self.extract(image,native_to_source=[2,0,0,2,0,0],raster_placement_id='r')
            diagonal=[r['start_uncertainty_px'] for r in refs
                      if len(r['points'])==2 and r['points'][0]['x']!=r['points'][1]['x']
                      and r['points'][0]['y']!=r['points'][1]['y']]
            self.assertTrue(diagonal)
            values.append(max(diagonal))
        self.assertGreater(values[1],values[0])

    def unequal_width_drawing(self, extension_width=1, stem_width=1, variable=False):
        image=Image.new('L',(240,160),255); d=ImageDraw.Draw(image)
        offset=(extension_width-1)//2
        left,right=30-offset,200+offset
        d.line((left,60,right,60),fill=0,width=stem_width)
        for x in (30,200):
            d.line((x,30,x,110),fill=0,width=extension_width)
            if variable: d.line((x,90,x,110),fill=0,width=7)
        d.line((left+10,50,left,60,left+10,70),fill=0,width=1)
        d.line((right-10,50,right,60,right-10,70),fill=0,width=1)
        return image

    def test_thick_extension_does_not_inherit_thin_stem_uncertainty(self):
        for transpose in (False,True):
            for variable,width,minimum in [(False,5,3),(True,1,4)]:
                with self.subTest(transpose=transpose,variable=variable):
                    image=self.unequal_width_drawing(extension_width=width,variable=variable)
                    if transpose: image=image.transpose(Image.Transpose.TRANSPOSE)
                    refs=self.extract(image,native_to_source=[2,0,0,2,0,0],raster_placement_id='r')
                    extensions=[r for r in refs if r['kind']=='extension']
                    self.assertEqual(len(extensions),2)
                    for ref in extensions:
                        self.assertGreaterEqual(ref['start_uncertainty_px'],minimum)
                        self.assertGreaterEqual(ref['end_uncertainty_px'],minimum)

    def test_thin_extension_does_not_inherit_thick_stem_uncertainty(self):
        for transpose in (False,True):
            with self.subTest(transpose=transpose):
                image=self.unequal_width_drawing(stem_width=5)
                if transpose: image=image.transpose(Image.Transpose.TRANSPOSE)
                refs=self.extract(image,native_to_source=[2,0,0,2,0,0],raster_placement_id='r')
                extensions=[r for r in refs if r['kind']=='extension']
                self.assertEqual(len(extensions),2)
                for ref in extensions:
                    self.assertAlmostEqual(ref['start_uncertainty_px'],1)
                    self.assertAlmostEqual(ref['end_uncertainty_px'],1)
                arrows=[r for r in refs if r['kind']=='arrow_tip']
                self.assertEqual(len(arrows),2)
                self.assertTrue(all(r['start_uncertainty_px']>=3 for r in arrows))

    def test_extension_width_uncertainty_stays_in_original_pixels(self):
        refs=self.extract(self.unequal_width_drawing(extension_width=5),
                          native_to_source=[1,0,0,1,0,0],raster_placement_id='r')
        extensions=[r for r in refs if r['kind']=='extension']
        self.assertEqual(len(extensions),2)
        self.assertTrue(all(r['start_uncertainty_px']>=6 and r['end_uncertainty_px']>=6 for r in extensions))

    def test_junction_local_widening_does_not_claim_thin_extension_error(self):
        for transpose in (False,True):
            with self.subTest(transpose=transpose):
                image=self.unequal_width_drawing()
                d=ImageDraw.Draw(image)
                for x in (30,200): d.line((x,64,x,66),fill=0,width=7)
                if transpose: image=image.transpose(Image.Transpose.TRANSPOSE)
                refs=self.extract(image,native_to_source=[2,0,0,2,0,0],raster_placement_id='r')
                extensions=[r for r in refs if r['kind']=='extension']
                self.assertEqual(len(extensions),2)
                self.assertTrue(all(r['start_uncertainty_px'] is None or r['start_uncertainty_px']>=4 for r in extensions))

    def test_single_pixel_junction_bridge_is_not_proven_arrow_support(self):
        for transpose in (False,True):
            for widened in (False,True):
                with self.subTest(transpose=transpose,widened=widened):
                    image=self.unequal_width_drawing()
                    if widened:
                        image.putpixel((31,62),0)
                        image.putpixel((199,62),0)
                    if transpose: image=image.transpose(Image.Transpose.TRANSPOSE)
                    refs=self.extract(image,native_to_source=[2,0,0,2,0,0],raster_placement_id='r')
                    extensions=[r for r in refs if r['kind']=='extension']
                    self.assertEqual(len(extensions),2)
                    for ref in extensions:
                        self.assertEqual(ref['raster_placement_id'],'r')
                        self.assertTrue(ref['visibility_verified'])
                        for key in ('start_uncertainty_px','end_uncertainty_px'):
                            if widened: self.assertTrue(ref[key] is None or ref[key]>=2,ref)
                            else: self.assertEqual(ref[key],1)

    def test_reference_limits_and_cancel_are_fatal(self):
        with self.assertRaisesRegex(DocumentError,'VECTOR_SEGMENT_LIMIT'):
            self.m.extract_reference_primitives({'image':self.drawing()},[1,0,0,1,0,0],
                replace(ResourcePolicy(),vector_segments=1),Deadline.after(30))
        with self.assertRaisesRegex(DocumentError,'CANCELLED'):
            self.m.extract_reference_primitives({'image':self.drawing()},[1,0,0,1,0,0],
                ResourcePolicy(),Deadline.after(30,lambda:True))

    def test_arrow_arms_consume_segment_budget_before_result_is_returned(self):
        policy=replace(ResourcePolicy(),vector_segments=13)
        with self.assertRaisesRegex(DocumentError,'VECTOR_SEGMENT_LIMIT'):
            self.m.extract_reference_primitives({'image':self.drawing()},[1,0,0,1,0,0],policy,Deadline.after(30))
        coordinates=[((30,60),(200,60)),((30,40),(30,100)),((200,40),(200,100)),
                     ((30,60),(40,50)),((30,60),(40,70)),((200,60),(190,50)),((200,60),(190,70)),
                     ((50,130),(180,130))]
        references=[dict(id=str(i),origin='pdf_vector',points=[dict(zip(('x','y'),a)),dict(zip(('x','y'),b))])
                    for i,(a,b) in enumerate(coordinates)]
        with self.assertRaisesRegex(DocumentError,'VECTOR_SEGMENT_LIMIT'):
            # The composite must support the full continuous native path:
            # one-pixel staircase diagonals do not, conservatively, do so.
            self.m.verify_pdf_references(references,self.drawing(3),[1,0,0,1,0,0],policy,Deadline.after(30))

    def test_native_pdf_visible_dimension_classifies_but_hidden_stroke_stays_unverified(self):
        from pdf_fixtures import Sketch,save_pdf
        from document_analysis import analyze_document
        from document_source import inspect_document
        with tempfile.TemporaryDirectory() as folder:
            root=Path(folder); path=root/'dimension.pdf'
            page=Sketch(240,160)
            for a,b in [((30,60),(200,60)),((30,40),(30,100)),((200,40),(200,100)),
                        ((30,60),(40,50)),((30,60),(40,70)),((200,60),(190,50)),((200,60),(190,70)),
                        ((50,130),(180,130))]:
                page.line(a,b,color=(0,0,0),width=1)
            # Explicit opaque composite cover hides the last native PDF line.
            page.rect((45,125,185,135),color=None,fill=(1,1,1))
            page.text((100,50),'170')
            save_pdf(path,page)
            req=dict(version=2,operation='document.inspect',request_id='r',source_id='s',input_path=str(path),page_number=1)
            inspected=inspect_document(req,root)
            self.assertTrue(all(not r.get('visibility_verified',False) for r in inspected['reference_primitives']))
            req.update(operation='document.analyze',part_id='p',revision=0,source_sha256=hashlib.sha256(path.read_bytes()).hexdigest(),
                work_area=dict(x0=10,y0=10,x1=230,y1=150),seed_point=None,mode='manual',threshold_mode='auto',
                threshold=None,simplification_source_units=.01)
            result=analyze_document(req,root)
            native=[r for r in result['reference_primitives'] if r['origin']=='pdf_vector']
            self.assertTrue(any(r['kind']=='arrow_tip' and r['visibility_verified'] for r in native))
            self.assertTrue(any(r['kind']=='extension' and r['visibility_verified'] for r in native))
            hidden=[r for r in native if r['points'][0]=={'x':50,'y':130} and r['points'][-1]=={'x':180,'y':130}]
            self.assertEqual(len(hidden),1)
            self.assertFalse(hidden[0]['visibility_verified'])
            self.assertTrue(all(r['start_uncertainty_px'] is None and r['raster_placement_id'] is None for r in native))
            self.assertEqual(result['text_spans'][0]['original_text'],'170')


if __name__=='__main__': unittest.main()
