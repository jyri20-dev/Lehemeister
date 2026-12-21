import sys,tempfile,unittest,math
from pathlib import Path
from PIL import Image,ImageDraw
import ezdxf
sys.path.insert(0,str(Path(__file__).resolve().parents[2]/'tools'/'drawing_import'))
from worker import process,area,stitch
from pdf_fixtures import Sketch,save_pdf

class PreparationTests(unittest.TestCase):
    def setUp(self):self.tmp=tempfile.TemporaryDirectory();self.root=Path(self.tmp.name)
    def tearDown(self):self.tmp.cleanup()
    def runfile(self,path,**opts):
        req={'input':str(path),'tolerance':.02,'join_tolerance':.05};req.update(opts)
        return process(req,self.root/'out')
    def dxf(self,units=4):
        doc=ezdxf.new('R2010');doc.units=units;return doc,doc.modelspace()
    def save(self,doc,name='detail.dxf'):
        p=self.root/name;doc.saveas(p);return p
    def test_dxf_dimensions_text_duplicates_open_lines(self):
        doc,msp=self.dxf();doc.layers.new('DIM');doc.layers.new('CUT')
        pts=[(0,0),(100,0),(100,50),(0,50),(0,0)]
        for a,b in zip(pts,pts[1:]):msp.add_line(a,b,dxfattribs={'layer':'CUT'})
        msp.add_line((100,0),(0,0),dxfattribs={'layer':'CUT'})
        msp.add_line((50,0),(50,-10),dxfattribs={'layer':'CUT'})
        msp.add_text('100 mm');msp.add_line((-5,-5),(105,-5),dxfattribs={'layer':'DIM'})
        result=self.runfile(self.save(doc))
        self.assertEqual(len(result['contours']),1);self.assertAlmostEqual(result['contours'][0]['area'],5000)
        self.assertEqual(result['stats']['duplicate_segments'],1);self.assertEqual(result['stats']['open_segments_removed'],1)
        self.assertEqual(result['stats']['removed_entities']['TEXT'],1);self.assertIn('DIM',result['stats']['excluded_layers'])
    def test_dxf_dimension_entity_is_removed(self):
        doc,msp=self.dxf();msp.add_lwpolyline([(0,0),(20,0),(20,10),(0,10)],close=True)
        dim=msp.add_linear_dim(base=(0,-5),p1=(0,0),p2=(20,0));dim.render()
        r=self.runfile(self.save(doc));self.assertEqual(len(r['contours']),1);self.assertEqual(r['stats']['removed_entities']['DIMENSION'],1)
    def test_dxf_circle_hole(self):
        doc,msp=self.dxf();msp.add_lwpolyline([(0,0),(100,0),(100,50),(0,50)],close=True);msp.add_circle((50,25),10)
        r=self.runfile(self.save(doc));self.assertEqual(len(r['contours']),2);self.assertEqual(r['contours'][1]['parent'],0)
        self.assertAlmostEqual(r['contours'][1]['area'],math.pi*100,delta=1)
    def test_dxf_inch_conversion(self):
        doc,msp=self.dxf(1);msp.add_lwpolyline([(0,0),(2,0),(2,1),(0,1)],close=True)
        r=self.runfile(self.save(doc));self.assertAlmostEqual(r['width'],50.8);self.assertTrue(r['stats']['units_known'])
    def test_dxf_unknown_units_requires_confirmation(self):
        doc,msp=self.dxf(0);msp.add_circle((0,0),10)
        self.assertFalse(self.runfile(self.save(doc))['stats']['units_known'])
    def test_layer_override_and_insert(self):
        doc,msp=self.dxf();doc.layers.new('DIM');block=doc.blocks.new('DETAIL');block.add_lwpolyline([(0,0),(20,0),(20,10),(0,10)],close=True)
        msp.add_blockref('DETAIL',(5,5),dxfattribs={'layer':'DIM'})
        r=self.runfile(self.save(doc),layers='DIM');self.assertEqual(len(r['contours']),1)
    def test_open_contour_is_rejected(self):
        doc,msp=self.dxf();msp.add_lwpolyline([(0,0),(20,0),(20,10)])
        with self.assertRaisesRegex(ValueError,'kontuure'):self.runfile(self.save(doc))
    def test_near_closed_gap(self):
        doc,msp=self.dxf();msp.add_lwpolyline([(0,0),(20,0),(20,10),(0,10),(0,.03)])
        self.assertEqual(len(self.runfile(self.save(doc))['contours']),1)
    def image(self,name='detail.png',line=False):
        im=Image.new('RGB',(240,160),'white');d=ImageDraw.Draw(im)
        if line:d.rectangle((20,20,219,139),outline='black',width=3);d.ellipse((90,50,149,109),outline='black',width=3)
        else:d.rectangle((20,20,219,139),fill='black');d.ellipse((90,50,149,109),fill='white')
        p=self.root/name;im.save(p);return p
    def test_raster_silhouette_hole(self):
        r=self.runfile(self.image());self.assertEqual(len(r['contours']),2);self.assertEqual(r['contours'][1]['parent'],0)
        self.assertAlmostEqual(r['width'],200);self.assertFalse(r['stats']['units_known'])
    def test_line_drawing_avoids_double_strokes(self):
        r=self.runfile(self.image(line=True),raster_mode='line');self.assertEqual(len(r['contours']),2)
    def test_jpg(self):
        r=self.runfile(self.image('detail.jpg'));self.assertEqual(len(r['contours']),2)
    def test_transparent_png(self):
        im=Image.new('RGBA',(100,100),(0,0,0,0));ImageDraw.Draw(im).rectangle((10,10,89,89),fill='black');p=self.root/'alpha.png';im.save(p)
        self.assertEqual(len(self.runfile(p)['contours']),1)
    def test_invert(self):
        im=Image.new('RGB',(100,100),'black');ImageDraw.Draw(im).rectangle((10,10,89,89),fill='white');p=self.root/'invert.png';im.save(p)
        self.assertEqual(len(self.runfile(p,invert=True)['contours']),1)
    def test_pdf_vector_removes_text_keeps_dimensions(self):
        page=Sketch(300,200);page.rect((20,20,220,120));page.text((20,160),'200 mm');p=save_pdf(self.root/'test.pdf',page)
        r=self.runfile(p);self.assertEqual(len(r['contours']),1);self.assertAlmostEqual(r['width'],200*25.4/72,places=5);self.assertFalse(r['stats']['units_known'])
    def test_pdf_raster(self):
        page=Sketch(300,200);page.rect((20,20,220,120),fill=(0,0,0));p=save_pdf(self.root/'scan.pdf',page)
        r=self.runfile(p,pdf_mode='raster');self.assertEqual(r['stats']['source'],'raster');self.assertEqual(len(r['contours']),1)
    def test_scanned_pdf_is_detected_without_changing_pdf_mode(self):
        image=Image.new('RGB',(300,200),'white');ImageDraw.Draw(image).rectangle((25,20,225,120),outline='black',width=3)
        scan=self.root/'scan.png';image.save(scan)
        page=Sketch(300,200);page.image((0,0,300,200),scan)
        pdf=save_pdf(self.root/'scanned.pdf',page)
        result=self.runfile(pdf)
        self.assertGreaterEqual(len(result['contours']),1)
        self.assertTrue(any('Automa' in text for text in result['stats']['warnings']))
        self.assertFalse(result['stats']['units_known'])
    def test_dxf_without_cut_contours_explains_layer_selection(self):
        doc,msp=self.dxf();doc.layers.new('DIM');msp.add_line((0,0),(50,0),dxfattribs={'layer':'DIM'})
        with self.assertRaisesRegex(ValueError,'DXF-is ei leitud suletud lõikekontuure'):
            self.runfile(self.save(doc))
    def test_pdf_page_selection(self):
        blank=Sketch();page=Sketch();page.rect((20,20,220,120));p=save_pdf(self.root/'pages.pdf',blank,page)
        self.assertEqual(len(self.runfile(p,page=2)['contours']),1)
        with self.assertRaisesRegex(ValueError,'lehte'):self.runfile(p,page=3)
    def test_broken_engineering_view_warns_instead_of_blocking(self):
        page=Sketch(842,595)
        page.rect((100,100,700,350))
        page.text((120,80),'3793');page.text((100,470),'Drawing number:')
        page.text((100,495),'Scale');page.text((100,510),'1:5')
        p=save_pdf(self.root/'broken.pdf',page)
        for mode in ('vector','raster'):
            with self.assertRaisesRegex(ValueError,'Määra kärbe'):self.runfile(p,pdf_mode=mode)
            result=self.runfile(p,pdf_mode=mode,crop=[10,10,90,70])
            self.assertTrue(result['stats']['partial_view_suspect'])
            self.assertTrue(any(w.startswith('Võimalik katkestatud või osaline vaade: mõõt 3793 mm ei mahu lehe mõõtkavas paberile') for w in result['stats']['warnings']))
            self.assertGreaterEqual(len(result['contours']),1)
    def test_complete_drawing_title_block_numbers_are_not_dimensions(self):
        # Order number, year, mass and sheet size stand on their own lines in the title block (SolidWorks PDFs);
        # a year in the drawing area is a revision note. None of them is a part dimension.
        page=Sketch(842,595)
        page.rect((100,100,700,350))
        page.text((120,80),'300');page.text((700,120),'2026')
        page.text((100,470),'Drawing number: 100234');page.text((400,470),'100234')
        page.text((100,490),'Date 25.09.2026');page.text((400,490),'2026')
        page.text((100,510),'SCALE 1:2');page.text((400,510),'Mass');page.text((450,510),'1250')
        page.text((400,530),'Sheet');page.text((450,530),'3000')
        p=save_pdf(self.root/'complete_title.pdf',page)
        for mode in ('vector','raster'):
            result=self.runfile(p,pdf_mode=mode,crop=[10,10,90,75])
            self.assertNotIn('partial_view_suspect',result['stats'])
            self.assertFalse(any('osaline vaade' in w for w in result['stats']['warnings']))
        self.assertEqual(len(self.runfile(p,crop=[10,10,90,75])['contours']),1)
    def test_partial_view_dimension_in_drawing_area_on_a3_warns(self):
        page=Sketch(1191,842)
        page.rect((150,150,1000,450));page.text((160,130),'3793')
        page.text((900,760),'Drawing number');page.text((1050,760),'100234')
        page.text((900,790),'Scale');page.text((1050,790),'1:5')
        p=save_pdf(self.root/'a3.pdf',page)
        result=self.runfile(p,crop=[5,5,95,70])
        self.assertTrue(result['stats']['partial_view_suspect'])
        self.assertTrue(any('mõõt 3793 mm' in w and 'leht 420 mm' in w for w in result['stats']['warnings']))
        self.assertEqual(len(result['contours']),1)
    def test_label_near_page_top_does_not_hide_drawing_area(self):
        # A revision table ('Rev') at the top of the sheet is not the title block: the dimension in the drawing area
        # below it must still be checked against the scale (the label rule counts only the lower half of the page).
        page=Sketch(1191,842)
        page.text((1000,40),'Rev');page.text((1050,40),'A')
        page.rect((150,150,1000,450));page.text((160,130),'3793')
        page.text((900,760),'Drawing number');page.text((1050,760),'100234')
        page.text((900,790),'Scale');page.text((1050,790),'1:5')
        p=save_pdf(self.root/'a3_rev_top.pdf',page)
        result=self.runfile(p,crop=[5,5,95,70])
        self.assertTrue(result['stats'].get('partial_view_suspect'))
    def test_broken_engineering_view_provides_explicit_pricing_envelope(self):
        page=Sketch(842,595)
        page.rect((100,100,700,350))
        page.text((100,75),'3793');page.text((100,470),'Drawing number: A1')
        page.text((100,490),'Scale');page.text((100,510),'1:5')
        page.text((100,530),'PLT 4 - 243x3793')
        p=save_pdf(self.root/'pricing.pdf',page)
        result=self.runfile(p,estimate_outline=True)
        self.assertEqual((result['width'],result['height']),(3793,243))
        self.assertEqual(result['stats']['source'],'pdf-estimate')
        self.assertTrue(result['stats']['estimated_only'])
        self.assertEqual(result['stats']['suggested_thickness_mm'],4)
        self.assertEqual(len(result['contours']),1)
        self.assertTrue(any('AINULT KALKULATSIOONIKS' in warning for warning in result['stats']['warnings']))
    def test_pricing_envelope_rejects_ambiguous_title_dimensions(self):
        page=Sketch();page.text((40,60),'PLT 4 - 243x3793')
        page.text((40,80),'PLT 6 - 250x4000')
        p=save_pdf(self.root/'ambiguous.pdf',page)
        with self.assertRaisesRegex(ValueError,'üheselt'):
            self.runfile(p,estimate_outline=True)
    def test_complete_technical_pdf_requires_single_view_crop(self):
        page=Sketch(842,595)
        page.rect((100,100,700,350))
        page.text((100,480),'Drawing number: A1');page.text((100,495),'Scale')
        page.text((100,510),'1:5')
        p=save_pdf(self.root/'complete.pdf',page)
        with self.assertRaisesRegex(ValueError,'Määra kärbe'):
            self.runfile(p)
        self.assertEqual(len(self.runfile(p,crop=[10,10,90,75])['contours']),1)
    def test_crop_excludes_outside_not_clips_contour(self):
        im=Image.new('RGB',(200,100),'white');d=ImageDraw.Draw(im);d.rectangle((10,10,70,80),fill='black');d.rectangle((120,10,180,80),fill='black');p=self.root/'two.png';im.save(p)
        r=self.runfile(p,crop=[0,0,50,100]);self.assertEqual(len(r['contours']),1)
    def test_invalid_crop(self):
        with self.assertRaisesRegex(ValueError,'Kärpeala'):self.runfile(self.image(),crop=[80,0,20,100])
    def test_output_does_not_modify_input(self):
        p=self.image();before=p.read_bytes();self.runfile(p);self.assertEqual(p.read_bytes(),before)
    def test_diagonally_touching_pixels(self):
        im=Image.new('RGB',(30,30),'white');d=ImageDraw.Draw(im);d.rectangle((2,2,10,10),fill='black');d.rectangle((11,11,20,20),fill='black');p=self.root/'diagonal.png';im.save(p)
        self.assertEqual(len(self.runfile(p)['contours']),2)

    def test_svg_vector(self):
        p=self.root/'detail.svg';p.write_text('<svg xmlns="http://www.w3.org/2000/svg" width="200" height="100"><rect x="10" y="10" width="180" height="80" fill="none" stroke="black"/></svg>')
        r=self.runfile(p);self.assertEqual(len(r['contours']),1);self.assertEqual(r['stats']['source'],'svg')
    def test_dxf_bulge(self):
        doc,msp=self.dxf();msp.add_lwpolyline([(0,0,1),(20,0,1)],format='xyb',close=True)
        r=self.runfile(self.save(doc));self.assertEqual(len(r['contours']),1);self.assertAlmostEqual(r['width'],20,delta=.05)
    def test_dxf_nonplanar_rejected(self):
        doc,msp=self.dxf();msp.add_line((0,0,1),(20,0,5))
        with self.assertRaisesRegex(ValueError,'3D'):self.runfile(self.save(doc))
    def test_pdf_curve(self):
        page=Sketch();page.circle((100,100),30);p=save_pdf(self.root/'circle.pdf',page)
        r=self.runfile(p);self.assertEqual(len(r['contours']),1);self.assertAlmostEqual(r['width'],60*25.4/72,delta=.05)
    def test_cli_response_and_error(self):
        import subprocess,json
        request=self.root/'request.json';response=self.root/'response.json'
        request.write_text(json.dumps({'input':str(self.image())}))
        worker=Path(__file__).resolve().parents[2]/'tools'/'drawing_import'/'worker.py'
        result=subprocess.run([sys.executable,str(worker),str(request),str(response)],capture_output=True)
        self.assertEqual(result.returncode,0);self.assertEqual(len(json.loads(response.read_text())['contours']),2)
        request.write_text(json.dumps({'input':str(self.root/'missing.png')}))
        result=subprocess.run([sys.executable,str(worker),str(request),str(response)],capture_output=True)
        self.assertNotEqual(result.returncode,0);self.assertIn('error',json.loads(response.read_text()))

if __name__=='__main__':unittest.main()
