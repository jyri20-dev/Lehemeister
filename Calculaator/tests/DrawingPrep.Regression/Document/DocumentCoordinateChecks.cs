using System.Text.Json;
using FinestSteelCalculator.Core.Models;

static class DocumentCoordinateChecks
{
    public static void Run(Action<bool,string> check)
    {
        bool Near(Point2D a, Point2D b) => Math.Abs(a.X-b.X)<=1e-9 && Math.Abs(a.Y-b.Y)<=1e-9;
        var policy = new DocumentScalePolicy();
        var boundary = policy.MatrixSingularityThreshold;
        var a = new Affine2D(2, 3, 5, 7, 11, 13);
        var b = new Affine2D(0, 1, -1, 0, 17, 19);
        var p = new Point2D(23, 29);
        check(Near(a.Map(p), new Point2D(202,285)), "affine coefficient order maps x and y correctly");
        check(Near(a.Then(b).Map(p),new Point2D(-268,221)) && Near(a.Then(b).Map(p), b.Map(a.Map(p))), "Then composes next after current");
        check(Near(a.Inverse().Map(a.Map(p)),p), "inverse returns original source point");
        var mirror = new Affine2D(-2,0,0,3,40,50);
        check(Near(mirror.Inverse().Map(mirror.Map(p)),p), "reflection is reversible");
        bool Invalid(Func<Affine2D> create) { try { create(); return false; } catch (ArgumentException) { return true; } }
        check(Invalid(()=>new Affine2D(1,0,0,Math.BitDecrement(boundary),0,0)), "singularity immediately below boundary rejected");
        check(Invalid(()=>new Affine2D(1,0,0,boundary,0,0)), "singularity at boundary rejected");
        check(!Invalid(()=>new Affine2D(1,0,0,Math.BitIncrement(boundary),0,0)), "singularity immediately above boundary accepted");
        check(Invalid(()=>new Affine2D(double.NaN,0,0,1,0,0)), "NaN matrix rejected");
        check(Invalid(()=>new Affine2D(1,0,0,1,double.PositiveInfinity,0)), "infinite translation rejected");
        check(Invalid(()=>new Affine2D(1,0,0,double.NegativeInfinity,0,0)), "infinite linear coefficient rejected");
        foreach (double scale in new[] {1e-200,1e200})
        {
            var scaled = new Affine2D(scale,0,0,scale,0,0);
            check(Near(scaled.Inverse().Map(scaled.Map(new Point2D(1,2))),new Point2D(1,2)), "relative determinant handles extreme finite scale " + scale);
        }
        var json=JsonSerializer.Serialize(a,DocumentJson.Options);
        check(json=="[2,3,5,7,11,13]", "matrix wire is six ordered numbers");
        check(Near(JsonSerializer.Deserialize<Affine2D>(json,DocumentJson.Options).Map(p),new Point2D(202,285)), "matrix wire round trip");
        bool BadJson(string value) { try { JsonSerializer.Deserialize<Affine2D>(value,DocumentJson.Options); return false; } catch(JsonException) { return true; } }
        check(BadJson("[1,0,0,1,0]") && BadJson("[1,0,0,1,0,0,7]") && BadJson("[1,0,0,0,0,0]"), "matrix wire rejects wrong length and singularity");
        bool ThrowsArgument(Action action) { try {action(); return false;} catch(ArgumentException) {return true;} }
        check(ThrowsArgument(()=>default(Affine2D).Inverse()) && ThrowsArgument(()=>a.Map(new(double.NaN,0))), "default singular matrix and nonfinite points are refused");
        bool InvalidEnum(string value) {try {JsonSerializer.Deserialize<DocumentSourceUnit>(value,DocumentJson.Options);return false;} catch(JsonException) {return true;} }
        check(InvalidEnum("0") && InvalidEnum("\"screen_pixel\""), "wire enums refuse numeric and unknown units");
        check(new DocumentRect(1,2,4,6).Width==3 && DocumentCoordinates.SourceYAxisPointsDown, "source bounds preserve double units and downwards Y convention");
    }
}
