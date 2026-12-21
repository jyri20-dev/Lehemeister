using System.Text.Json;
using FinestSteelCalculator.Core.Geometry;
using FinestSteelCalculator.Core.Models;

namespace FinestSteelCalculator.Core.Services;

/// <summary>Quantity-preserving transaction for rebuilding a subset of sheets.</summary>
public static class LayoutRebuild
{
    public static List<Part> Parts(IReadOnlyList<NestSheet> sheets)
        => sheets.SelectMany(s => s.PlacedParts.Select(p => (p.Part, Count: Math.Max(1, s.RepeatCount))))
            .GroupBy(p => p.Part.Id).Select(g =>
            {
                // Solver input is independent of the accepted project, including its contour lists.
                var part = JsonSerializer.Deserialize<Part>(JsonSerializer.Serialize(g.First().Part))!;
                part.Quantity = g.Sum(p => p.Count);
                return part;
            }).ToList();

    public sealed record Window(List<NestSheet> Retained,List<NestSheet> Selected);
    public static Window SparseWindow(IReadOnlyList<NestSheet> sheets,int maxPhysicalSheets)
    {
        int left=Math.Max(0,maxPhysicalSheets);
        var chosen=new Dictionary<int,int>();
        foreach(var i in Enumerable.Range(0,sheets.Count).OrderBy(i=>sheets[i].UtilPct).ThenBy(i=>i))
        {
            int take=Math.Min(left,Math.Max(1,sheets[i].RepeatCount));
            if(take==0)break;chosen[i]=take;left-=take;
        }
        static NestSheet Copy(NestSheet s,int repeats)=>new(){Index=s.Index,Width=s.Width,Height=s.Height,
            SheetName=s.SheetName,RepeatCount=repeats,RemnantAlongX=s.RemnantAlongX,StartCorner=s.StartCorner,StockRemnantId=s.StockRemnantId,StockRemnantNumber=s.StockRemnantNumber,PlacedParts=s.PlacedParts.ToList()};
        var retained=new List<NestSheet>();var selected=new List<NestSheet>();
        for(int i=0;i<sheets.Count;i++)
        {
            var sheet=sheets[i];int take=chosen.GetValueOrDefault(i);int rest=Math.Max(1,sheet.RepeatCount)-take;
            if(take>0)selected.Add(Copy(sheet,take));if(rest>0)retained.Add(Copy(sheet,rest));
        }
        return new(retained,selected);
    }

    /// <summary>Only retain an incumbent for exactly the same quantities and production geometry/permissions.</summary>
    public static bool MatchesInput(IReadOnlyList<NestSheet> sheets,IReadOnlyList<Part> parts)
    {
        var prior=Parts(sheets);if(prior.Count!=parts.Count)return false;
        static string Shape(Part p)=>JsonSerializer.Serialize(new{p.Id,p.WidthMm,p.HeightMm,p.ThicknessMm,p.MaterialKey,
            p.Outlines,Machining=PartPathGeometry.Fingerprint(p.OpenCutPaths,p.EngravingPaths),p.AllowedAngles,p.Mirrorable,p.IncludeInterior,p.AllowPartsInHoles,p.Name,p.TwinLineAllowed,
            p.MicrotabsEnabled,p.MicrotabCount,p.MicrotabSpacingMm,p.UnitPrice,p.CutTimeMin,p.CutTimeStatus,Estimate=p.IsEstimateOnly});
        var requested=parts.GroupBy(p=>p.Id).ToDictionary(g=>g.Key,g=>g.ToList());
        return prior.All(p=>requested.TryGetValue(p.Id,out var values) && values.Count==1
            && p.Quantity==values[0].Quantity && Shape(p)==Shape(values[0]));
    }

    public static bool CanReplace(IReadOnlyList<NestSheet> original, IReadOnlyList<NestSheet> candidate, NestRules rules)
    {
        if (candidate.Count == 0 || NestValidator.Validate(candidate, rules).Count != 0) return false;
        static Dictionary<string, int> Counts(IReadOnlyList<NestSheet> sheets)
            => sheets.SelectMany(s => s.PlacedParts.Select(p => (p.Part.Id, Count: Math.Max(1, s.RepeatCount))))
                .GroupBy(p => p.Id).ToDictionary(g => g.Key, g => g.Sum(p => p.Count));
        var before = Counts(original); var after = Counts(candidate);
        if (before.Count != after.Count || before.Any(p => after.GetValueOrDefault(p.Key) != p.Value)) return false;
        double oldArea = original.Sum(s => s.Width * s.Height * Math.Max(1, s.RepeatCount));
        double newArea = candidate.Sum(s => s.Width * s.Height * Math.Max(1, s.RepeatCount));
        if (newArea > oldArea + 0.01) return false;
        // Equal surface must not increase the number of physical sheets.
        if(newArea < oldArea - 0.01)return true;
        int oldSheets=original.Sum(s=>Math.Max(1,s.RepeatCount)),newSheets=candidate.Sum(s=>Math.Max(1,s.RepeatCount));
        if(newSheets!=oldSheets)return newSheets<oldSheets;
        double oldTail=original.Min(s=>SheetRemnant.Of(s,rules.EffectiveGap).UsedArea);
        double newTail=candidate.Min(s=>SheetRemnant.Of(s,rules.EffectiveGap).UsedArea);
        if(Math.Abs(newTail-oldTail)>0.01)return newTail<oldTail;
        return candidate.Count<=original.Count;
    }
}
