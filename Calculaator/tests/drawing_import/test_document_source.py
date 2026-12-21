import hashlib, importlib.util, io, sys, tempfile, time, unittest
from dataclasses import replace
from pathlib import Path
from pdf_fixtures import Sketch, save_pdf
from PIL import Image, ImageDraw
sys.path.insert(0,str(Path(__file__).resolve().parents[2]/'tools'/'drawing_import'))

class SourceTests(unittest.TestCase):
    def setUp(self):
        self.assertIsNotNone(importlib.util.find_spec('document_source'),'document source inspection is missing')
        import document_source as source
        import document_contracts as contracts
        import document_analysis as analysis
        self.s=source; self.c=contracts; self.a=analysis
        self.tmp=tempfile.TemporaryDirectory(); self.addCleanup(self.tmp.cleanup); self.root=Path(self.tmp.name)

    def req(self,path,**updates):
        req={'version':2,'operation':'document.inspect','request_id':'r','source_id':'s','input_path':str(path),'page_number':1}; req.update(updates); return req

    def analyze(self,req,area,**updates):
        return dict(req,operation='document.analyze',part_id='part',revision=7,source_sha256=hashlib.sha256(Path(req['input_path']).read_bytes()).hexdigest(),work_area=dict(zip(('x0','y0','x1','y1'),area)),seed_point=None,mode='trace',threshold_mode='auto',threshold=None,simplification_source_units=.1,**updates)

    def pdf(self,rotation=90):
        image=Image.new('RGB',(1000,600),'white'); ImageDraw.Draw(image).rectangle((90,190,110,210),fill='black'); data=io.BytesIO(); image.save(data,format='PNG')
        page=Sketch(600,400).image((50,30,550,330),data.getvalue()).line((100,130),(110,130),color=(1,0,0)).text((100,130),'X')
        return save_pdf(self.root/f'page-{rotation}.pdf',page,crop=(50,30,550,330),rotation=rotation)

    def test_pdf_shifted_crop_rotation_image_vector_text_alignment(self):
        for rotation,wh in [(0,(500,300)),(90,(300,500)),(180,(500,300)),(270,(300,500))]:
            page=self.s.inspect_document(self.req(self.pdf(rotation)),self.root/f'out{rotation}')
            self.assertEqual((page['bounds']['x1'],page['bounds']['y1']),wh)
            self.assertEqual((page['raster_placements'][0]['native_width'],page['raster_placements'][0]['native_height']),(1000,600))
            if rotation==90:
                from document_coordinates import map_point
                self.assertEqual(map_point(page['raster_placements'][0]['native_to_source'],(100,200)),(200,50))
                self.assertEqual(page['reference_primitives'][0]['points'][0],{'x':200,'y':50})
                self.assertEqual(page['raster_placements'][0]['clip_polygon'],[])
                self.assertTrue(page['text_spans'])
                # Quad top = baseline - (1 + Helvetica descent -0.207) x font size 11 (the em box).
                self.assertAlmostEqual(page['text_spans'][0]['quad'][0]['x'],208.723,places=3)
                self.assertAlmostEqual(page['text_spans'][0]['quad'][0]['y'],50,places=6)

    def test_preview_size_has_no_effect_on_analysis_native_pixels(self):
        path=self.root/'native.png'; image=Image.new('RGB',(3000,900),'white'); ImageDraw.Draw(image).rectangle((1000,100,1004,700),fill='black'); image.save(path)
        request=self.req(path); analysis=self.analyze(request,(900,50,1100,750))
        for size in (2048,512):
            policy=replace(self.c.ResourcePolicy(),preview_side=size); out=self.root/str(size)
            page=self.s.inspect_document(request,out,policy=policy)
            tile=self.a.build_analysis_tile(analysis,out,policy,self.c.Deadline.after(20))
            self.assertEqual((tile['native_width'],tile['native_height']),(200,700))
            self.assertEqual(tile['tile_to_source'],[1,0,0,1,900,50])
            with Image.open(out/tile['image_path']) as actual:
                self.assertEqual(actual.getpixel((100,100)),0); self.assertEqual(actual.getpixel((99,100)),255)
            with Image.open(out/page['preview_path']) as preview:self.assertEqual(preview.width,size)

    def test_exif_rotations_and_mirroring_preserve_pixels(self):
        for orientation,size,expected in [(2,(40,20),(34,4)),(6,(20,40),(15,5)),(8,(20,40),(4,34))]:
            image=Image.new('RGB',(40,20),'white'); ImageDraw.Draw(image).rectangle((4,3,7,6),fill='black'); exif=Image.Exif(); exif[274]=orientation
            path=self.root/f'exif{orientation}.png'; image.save(path,exif=exif)
            req=self.req(path); out=self.root/f'exif-out{orientation}'
            page=self.s.inspect_document(req,out); self.assertEqual((page['bounds']['x1'],page['bounds']['y1']),size)
            tile=self.a.build_analysis_tile(self.analyze(req,(0,0,*size)),out,self.c.ResourcePolicy(),self.c.Deadline.after(20))
            with Image.open(out/tile['image_path']) as actual:self.assertEqual(actual.getpixel(expected),0)

    def test_pdf_composite_masks_clipping_and_repeated_references(self):
        image=Image.new('RGBA',(100,100),(0,0,0,0)); ImageDraw.Draw(image).rectangle((20,20,80,80),fill=(0,0,0,255)); data=io.BytesIO(); image.save(data,format='PNG')
        # Clip all drawing commands to the upper half; second placement remains metadata only.
        page=Sketch(100,100).clip((0,0,100,50)).image((0,0,50,50),data.getvalue()).image((50,50,100,100),data.getvalue())
        path=save_pdf(self.root/'masked.pdf',page); req=self.req(path); out=self.root/'masked-out'
        page=self.s.inspect_document(req,out); self.assertEqual(len(page['raster_placements']),2)
        tile=self.a.build_analysis_tile(self.analyze(req,(0,0,100,100)),out,self.c.ResourcePolicy(),self.c.Deadline.after(20))
        from document_coordinates import map_point
        with Image.open(out/tile['image_path']) as actual:
            for source,value in [((5,5),255),((25,25),0),((75,75),255)]:
                x,y=map_point(tile['source_to_tile'],source); self.assertEqual(actual.getpixel((int(x),int(y))),value)

    def test_hash_change_and_outside_roi_rejected(self):
        path=self.pdf(); req=self.analyze(self.req(path),(0,0,100,100)); path.write_bytes(path.read_bytes()+b'\n')
        with self.assertRaisesRegex(self.c.DocumentError,'SOURCE_CHANGED'):self.a.build_analysis_tile(req,self.root/'out',self.c.ResourcePolicy(),self.c.Deadline.after(20))
        req=self.analyze(self.req(path),(-1,0,100,100))
        with self.assertRaisesRegex(self.c.DocumentError,'INVALID_ROI'):self.a.build_analysis_tile(req,self.root/'out',self.c.ResourcePolicy(),self.c.Deadline.after(20))

    def test_pdf_native_density_limit_fails_before_rendering(self):
        path=self.pdf(); req=self.analyze(self.req(path),(0,0,300,500)); policy=replace(self.c.ResourcePolicy(),roi_pixels=100)
        with self.assertRaisesRegex(self.c.DocumentError,'ROI_PIXEL_LIMIT'):self.a.build_analysis_tile(req,self.root/'out',policy,self.c.Deadline.after(20))
        self.assertFalse((self.root/'out').exists())

    def test_pdf_metadata_limits_have_distinct_codes(self):
        req=self.req(self.pdf())
        for field,code in [('image_references','IMAGE_REFERENCE_LIMIT'),('text_spans','TEXT_SPAN_LIMIT'),('vector_segments','VECTOR_SEGMENT_LIMIT'),('source_pixels','SOURCE_PIXEL_LIMIT')]:
            with self.subTest(field=field), self.assertRaisesRegex(self.c.DocumentError,code):
                self.s.inspect_document(req,self.root/'out',replace(self.c.ResourcePolicy(),**{field:0}))
        self.assertFalse((self.root/'out').exists())

    def test_fractional_rotated_pdf_roi_uses_native_density(self):
        image=Image.new('RGB',(1000,600),'white'); ImageDraw.Draw(image).rectangle((95,195,105,205),fill='black')
        data=io.BytesIO(); image.save(data,format='PNG')
        path=save_pdf(self.root/'dense.pdf',Sketch(100,100).image((0,0,100,60),data.getvalue()),rotation=90)
        req=self.analyze(self.req(path),(75.25,5.25,85.25,15.25)); out=self.root/'dense-out'
        tile=self.a.build_analysis_tile(req,out,self.c.ResourcePolicy(),self.c.Deadline.after(20))
        # Native scale .1 pt/pixel requires 10px/pt, above the 300dpi floor.
        self.assertAlmostEqual(tile['tile_to_source'][0],.1)
        self.assertEqual((tile['native_width'],tile['native_height']),(101,101))
        from document_coordinates import map_point
        px,py=map_point(tile['source_to_tile'],(80,10))
        with Image.open(out/tile['image_path']) as actual:
            self.assertEqual(actual.getpixel((int(px),int(py))),0)

    def test_inspection_rejects_artifact_target_aliasing_source(self):
        from document_contracts import artifact_name
        path=self.root/'original.png'; Image.new('RGB',(20,20),'white').save(path)
        req=self.req(path); digest=hashlib.sha256(path.read_bytes()).hexdigest()
        destination=self.root/artifact_name(dict(req,source_sha256=digest),'preview')
        destination.parent.mkdir(); destination.write_bytes(path.read_bytes()); req['input_path']=str(destination)
        before=destination.read_bytes()
        with self.assertRaisesRegex(self.c.DocumentError,'ARTIFACT_SOURCE_COLLISION'):
            self.s.inspect_document(req,self.root)
        self.assertEqual(destination.read_bytes(),before)

    def test_reflected_pdf_image_maps_native_mark_to_composite(self):
        image=Image.new('RGB',(100,100),'white'); ImageDraw.Draw(image).rectangle((15,25,25,35),fill='black')
        data=io.BytesIO(); image.save(data,format='PNG')
        # PDF graphics-state reflection around page centre; source Y stays down.
        page=Sketch(100,100).transform(-1,0,0,1,100,0).image((0,0,100,100),data.getvalue())
        path=save_pdf(self.root/'reflected.pdf',page); req=self.req(path); out=self.root/'reflected-out'
        page=self.s.inspect_document(req,out)
        from document_coordinates import map_point
        self.assertEqual(map_point(page['raster_placements'][0]['native_to_source'],(20,30)),(80,30))
        tile=self.a.build_analysis_tile(self.analyze(req,(70,20,90,40)),out,self.c.ResourcePolicy(),self.c.Deadline.after(20))
        px,py=map_point(tile['source_to_tile'],(80,30))
        with Image.open(out/tile['image_path']) as actual:self.assertEqual(actual.getpixel((int(px),int(py))),0)

    def test_userunit_offset_crop_all_rotations_align_metadata_preview_and_roi(self):
        # Hand-derived source coordinates, independently checked against rendered pixels.
        cases=[
            # Text quad top: baseline 20 - 0.793 x font size 10 (em box, Helvetica descent -0.207), times UserUnit.
            (2,0,(200,120),(20,40),(20,24.14)),
            (2,90,(120,200),(80,20),(95.86,20)),
            (2,180,(200,120),(180,80),(180,95.86)),
            (2,270,(120,200),(40,180),(24.14,180)),
            (.5,0,(50,30),(5,10),(5,6.035)),
            (.5,90,(30,50),(20,5),(23.965,5)),
            (.5,180,(50,30),(45,20),(45,23.965)),
            (.5,270,(30,50),(10,45),(6.035,45))]
        from document_coordinates import map_point, inverse
        for unit,rotation,size,mark,text_corner in cases:
            with self.subTest(unit=unit,rotation=rotation):
                image=Image.new('RGB',(100,60),'white')
                ImageDraw.Draw(image).rectangle((6,16,14,24),fill='black')
                data=io.BytesIO(); image.save(data,format='PNG')
                page=Sketch(160,120).image((30,20,130,80),data.getvalue()).line((40,40),(44,40)).text((40,40),'X',fontsize=10)
                path=save_pdf(self.root/f'unit-{unit}-{rotation}.pdf',page,crop=(30,20,130,80),rotation=rotation,user_unit=unit)
                before=path.read_bytes(); req=self.req(path); out=self.root/f'unit-out-{unit}-{rotation}'
                inspected=self.s.inspect_document(req,out)
                self.assertEqual(inspected['bounds'],{'x0':0,'y0':0,'x1':size[0],'y1':size[1]})
                self.assertEqual(map_point(inspected['raster_placements'][0]['native_to_source'],(10,20)),mark)
                self.assertEqual(inspected['reference_primitives'][0]['points'][0],dict(zip(('x','y'),mark)))
                for axis,want in zip(('x','y'),text_corner):
                    self.assertAlmostEqual(inspected['text_spans'][0]['quad'][0][axis],want,places=3)
                with Image.open(out/inspected['preview_path']) as preview:
                    px,py=map_point(inverse(inspected['preview_to_source']),mark)
                    self.assertLess(preview.getpixel((int(px),int(py))),20)
                tile=self.a.build_analysis_tile(self.analyze(req,(0,0,*size)),out,self.c.ResourcePolicy(),self.c.Deadline.after(20))
                px,py=map_point(tile['source_to_tile'],mark)
                with Image.open(out/tile['image_path']) as actual:
                    self.assertLess(actual.getpixel((int(px),int(py))),20)
                    self.assertEqual(actual.getpixel((actual.width//2,actual.height//2)),255)
                self.assertEqual(path.read_bytes(),before)

    def test_userunit_large_preview_is_bounded_before_renderer_allocation(self):
        from unittest.mock import patch
        from document_pdf import PdfPage
        original=PdfPage.render
        # Wrap the real allocation call: fail before an oversized bitmap is allocated.
        def checked_render(page,scale,*args,**kwargs):
            left,top,right,bottom=page.pixel_rect(scale,*args,**kwargs)
            self.assertLessEqual(max(right-left,bottom-top),2048)
            return original(page,scale,*args,**kwargs)
        for rotation,size in [(0,(3000,2000)),(90,(2000,3000)),(180,(3000,2000)),(270,(2000,3000))]:
            with self.subTest(rotation=rotation):
                page=Sketch(1500,1000).rect((10,20,20,30),color=None,fill=(0,0,0))
                path=save_pdf(self.root/f'large-unit-{rotation}.pdf',page,rotation=rotation,user_unit=2)
                out=self.root/f'large-unit-out-{rotation}'
                with patch.object(PdfPage,'render',checked_render):
                    inspected=self.s.inspect_document(self.req(path),out)
                self.assertEqual((inspected['bounds']['x1'],inspected['bounds']['y1']),size)
                with Image.open(out/inspected['preview_path']) as preview:
                    self.assertEqual(max(preview.size),2048)

    def test_cmyk_jpeg_inspection_and_native_roi_preserve_colors(self):
        image=Image.new('CMYK',(120,40),(0,0,0,0)); draw=ImageDraw.Draw(image)
        draw.rectangle((40,0,79,39),fill=(0,0,0,255))
        draw.rectangle((80,0,119,39),fill=(255,0,0,0))
        path=self.root/'cmyk.jpg'; image.save(path,quality=100); before=path.read_bytes()
        req=self.req(path); out=self.root/'cmyk-out'
        from worker import dispatch
        response=dispatch(req,out)
        self.assertTrue(response['ok'],response)
        inspected=response['page']
        self.assertEqual(inspected['bounds'],{'x0':0,'y0':0,'x1':120,'y1':40})
        self.assertEqual(inspected['preview_to_source'],[1,0,0,1,0,0])
        with Image.open(out/inspected['preview_path']) as preview:
            self.assertEqual(preview.format,'PNG')
            rgb=preview.convert('RGB')
            for point,want in [((20,20),(255,255,255)),((60,20),(0,0,0)),((100,20),(0,255,255))]:
                for channel,expected in zip(rgb.getpixel(point),want):self.assertAlmostEqual(channel,expected,delta=2)
        tile=self.a.build_analysis_tile(self.analyze(req,(10,10,110,30)),out,self.c.ResourcePolicy(),self.c.Deadline.after(20))
        self.assertEqual(tile['tile_to_source'],[1,0,0,1,10,10])
        with Image.open(out/tile['image_path']) as actual:
            self.assertEqual(actual.size,(100,20))
            for point,want in [((10,10),255),((50,10),0),((90,10),179)]:
                self.assertAlmostEqual(actual.getpixel(point),want,delta=2)
        self.assertEqual(path.read_bytes(),before)

if __name__=='__main__': unittest.main()
