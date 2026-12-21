import importlib.util, math, sys, unittest
from pathlib import Path
sys.path.insert(0, str(Path(__file__).resolve().parents[2] / 'tools' / 'drawing_import'))

class CoordinateTests(unittest.TestCase):
    def setUp(self):
        self.assertIsNotNone(importlib.util.find_spec('document_coordinates'), 'native coordinate API is missing')
        import document_coordinates
        self.c = document_coordinates

    def test_crop_local_rotation_and_native_alignment(self):
        for rotation, size, expected in [(0,(500,300),(50,100)),(90,(300,500),(200,50)),(180,(500,300),(450,200)),(270,(300,500),(100,450))]:
            matrix, bounds = self.c.page_coordinates((50,30,550,330),rotation)
            self.assertEqual(bounds,[0,0,*size])
            self.assertEqual(self.c.map_point(matrix,(50,100)),expected)
        native=[0,.5,-.5,0,300,0]
        self.assertEqual(self.c.map_point(native,(100,200)),(200,50))
        self.assertEqual(self.c.map_point(self.c.inverse(native),(200,50)),(100,200))

    def test_composition_and_reflection(self):
        native=[-.5,0,0,.5,500,0]
        rotation,_=self.c.page_coordinates((50,30,550,330),90)
        combined=self.c.then(native,rotation)
        self.assertEqual(self.c.map_point(combined,(100,200)),(200,450))
        self.assertEqual(self.c.minimum_scale(combined),.5)

    def test_relative_singular_rejected_and_small_valid_transform_retained(self):
        for matrix in ([1,0,0,1e-13,0,0],[float('nan'),0,0,1,0,0]):
            with self.assertRaises(ValueError): self.c.inverse(matrix)
        self.assertEqual(self.c.map_point(self.c.inverse([1e-8,0,0,1e-8,0,0]),(1,2)),(1e8,2e8))

if __name__=='__main__': unittest.main()
