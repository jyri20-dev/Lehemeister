using System.Text.Json;
using FinestSteelCalculator.Core.Geometry;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Infrastructure.Services;

namespace FinestSteelCalculator.App.Wpf.Services;

/// <summary>Conservative default selection for a framed technical drawing. Alternatives stay reviewable.
/// With <see cref="DrawingHints"/> (what the DWG/DXF itself says: dimensions and text positions) the title block is recognised
/// by its texts and the principal view by the dimensions that sit on it; without hints the largest inner contour is chosen.</summary>
public static class DrawingContourSelection
{
    private readonly record struct Box(double MinX, double MinY, double MaxX, double MaxY)
    {
        public double Width => MaxX - MinX;
        public double Height => MaxY - MinY;
        public double Area => Width * Height;
        public bool Holds(double x, double y, double pad) => x >= MinX - pad && x <= MaxX + pad && y >= MinY - pad && y <= MaxY + pad;
        public bool Holds(Box inner, double tolerance) => inner.MinX >= MinX - tolerance && inner.MaxX <= MaxX + tolerance && inner.MinY >= MinY - tolerance && inner.MaxY <= MaxY + tolerance;
    }

    private static Box BoxOf(PreparedContour c)
    {
        double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;
        foreach (var p in c.Points) { if (p.X < minX) minX = p.X; if (p.X > maxX) maxX = p.X; if (p.Y < minY) minY = p.Y; if (p.Y > maxY) maxY = p.Y; }
        return new Box(minX, minY, maxX, maxY);
    }

    public static bool Apply(PreparedDrawing drawing) => Apply(drawing, drawing.Hints);

    public static bool Apply(PreparedDrawing drawing, DrawingHints? hints)
    {
        var contours=drawing.Contours;
        if(contours.Count<4)return false;
        var boxes=contours.ToDictionary(c=>c,BoxOf);
        double Width(PreparedContour c)=>boxes[c].Width;
        double Height(PreparedContour c)=>boxes[c].Height;
        // A bounding box prefilter keeps the point-in-polygon test off the pairs that cannot nest.
        bool Contains(PreparedContour a,PreparedContour b)=>boxes[a].Holds(boxes[b],1e-6)&&b.Points.All(p=>NestGeometry.Contains(a.Points,p));
        var frame=contours.OrderByDescending(c=>c.Area).FirstOrDefault(c=>
            Width(c)>200&&Height(c)>150&&c.Area/(Width(c)*Height(c))>.98
            &&Math.Abs(Math.Max(Width(c),Height(c))/Math.Min(Width(c),Height(c))-Math.Sqrt(2))<.04
            &&contours.Count(o=>o!=c&&Contains(c,o))>=3);
        if(frame==null)return false;
        // A paper frame is removed, rather than left available to "select all" as a part.
        contours.Remove(frame);
        drawing.Sheet=(Width(frame),Height(frame));
        PreparedContour? main=null;
        MainView? choice=null;
        string basis="area";
        if(hints!=null&&hints.Dimensions.Count>0)
        {
            choice=DimensionAnchoredMain(contours,boxes,Contains,frame,hints);
            main=choice.Main;
            if(main!=null)basis="dimensions";
            foreach(var tb in choice.TitleBlocks)drawing.TitleBlocks.Add(tb.Id);
        }
        if(main==null)
        {
            var titles=hints==null?new HashSet<PreparedContour>():TitleBlocks(contours,boxes,hints,new Dictionary<PreparedContour,int>(),frame.Area*.35);
            foreach(var tb in titles)drawing.TitleBlocks.Add(tb.Id);
            main=contours.Where(c=>!titles.Contains(c)&&Contains(frame,c)&&c.Area<frame.Area*.8&&c.Area>frame.Area*.01)
                .OrderByDescending(c=>c.Area).FirstOrDefault();
        }
        if(main==null){contours.Insert(0,frame);drawing.Sheet=null;return false;}
        // A view as the part it would make: the outline and its holes. Almost coincident nested outlines are an alternative outline, not a hole
        // occupying the whole part. Concentric circles on a technical drawing can describe several machining diameters: the innermost candidate
        // is kept and the interpretation is left to the operator's review.
        (List<PreparedContour> Selected,int Holes) SelectView(PreparedContour view)
        {
            var inside=contours.Where(c=>c!=view&&Contains(view,c)).ToList();
            var holes=inside.Except(inside.Where(c=>c.Area/view.Area>.95)).ToList();
            var chosenHoles=holes.Where(hole=>!holes.Any(other=>other!=hole&&other.Area<hole.Area&&Contains(hole,other))).ToList();
            var selected=new List<PreparedContour>{view};
            selected.AddRange(chosenHoles);
            return (selected,chosenHoles.Count);
        }
        foreach(var c in contours)c.Selected=false;
        foreach(var c in SelectView(main).Selected)c.Selected=true;
        drawing.Stats["selection_note"]=JsonSerializer.SerializeToElement(basis=="dimensions"
            ?"Leheraam eemaldatud. Põhivaateks valiti joonise mõõtudega varustatud kontuuridest suurim (päris suuruse järgi); kirjanurk, külgvaated ja avade kandidaadid on eraldi. Kontrolli põhivaadet ja avade mõõte eelvaates."
            :"Leheraam eemaldatud. Valitud põhivaate kontuur ja avade kandidaadid; külgvaated ning kirjanurk jäeti valimata. Kontrolli avade mõõte ja põhivaadet eelvaates.");
        drawing.Stats["main_view_basis"]=JsonSerializer.SerializeToElement(basis);
        if(choice!=null&&choice.Similar.Count>0)
        {
            // Several similar views: which one is the part is the operator's decision (Jüri 08.10). The program lists the candidates, says what
            // each of them would be (contours, size at its own scale) and which one it would have taken; nothing is final until the operator chooses.
            var views=new List<PreparedContour>{main};
            views.AddRange(choice.Similar);
            views.AddRange(choice.Large);
            views=views.OrderByDescending(v=>boxes[v].MaxY).ThenBy(v=>boxes[v].MinX).ToList();
            for(int i=0;i<views.Count;i++)
            {
                var view=views[i];
                var made=SelectView(view);
                drawing.ViewCandidates.Add(new ViewCandidate
                {
                    Index=i,ContourId=view.Id,SelectedIds=made.Selected.Select(c=>c.Id).ToList(),Holes=made.Holes,
                    Dimensions=choice.Dimensions.GetValueOrDefault(view),DrawnWidth=boxes[view].Width,DrawnHeight=boxes[view].Height,
                    Recommended=view==main,Scale=EvaluateScale(drawing,made.Selected)
                });
            }
            drawing.ActiveView=views.IndexOf(main);
            string Size(ViewCandidate v)=>FormattableString.Invariant($"#{v.ContourId+1} {v.DrawnWidth:0.##} × {v.DrawnHeight:0.##}");
            var all=drawing.ViewCandidates;
            // The candidates are listed by drawn size, but the program's pick is the largest by real size: with different scales those two are not the same
            // view, so the pick says its real size (when its own dimensions measure one) and what "largest" means.
            var picked=all[drawing.ActiveView];
            string pickedSize=Size(picked)+(picked.ScaleFactor>0?FormattableString.Invariant($" (päris {picked.RealWidth:0.##} × {picked.RealHeight:0.##} mm)"):"");
            drawing.Stats["main_view_alternatives"]=JsonSerializer.SerializeToElement(choice.Similar.Select(c=>c.Id).ToArray());
            drawing.Stats["main_view_warning"]=JsonSerializer.SerializeToElement($"Joonisel on {all.Count} sarnast vaadet (joonistatud suurus): {string.Join(", ",all.Select(Size))}. Programm ei tea, milline neist on lõigatav detail: vali vaade ise (soovitus oli {pickedSize}, suurim päris suuruse järgi).");
        }
        drawing.Stats["frame_removed"]=JsonSerializer.SerializeToElement(true);
        return true;
    }

    /// <summary>The operator's decision between the similar views of a drawing (<see cref="PreparedDrawing.ViewCandidates"/>): the contours of the chosen view
    /// become the selection, the scale is worked out again from that view's own dimensions and the program's guess (statistics main_view_warning) is
    /// replaced by the decision (main_view_choice). False when there is no such candidate.</summary>
    public static bool ChooseView(PreparedDrawing drawing,int index)
    {
        if(!SelectCandidate(drawing,index))return false;
        drawing.ViewChosenByOperator=true;
        var candidate=drawing.ViewCandidates[index];
        var stats=drawing.Stats;
        // the program's guess and an earlier decision of the operator both give way to this one
        string? guess=stats.TryGetValue("main_view_warning",out var warning)?warning.GetString():null;
        string? earlier=stats.TryGetValue("main_view_choice",out var previous)?previous.GetString():null;
        stats.Remove("main_view_warning");
        string note=$"Vaade valitud: vaade {index+1}/{drawing.ViewCandidates.Count} (kontuur #{candidate.ContourId+1}), "
            +(candidate.ScaleFactor>0?$"päris suurus {candidate.SizeText} mm"
                :candidate.ScaleAssumed?FormattableString.Invariant($"suurus {candidate.DrawnWidth:0.#} × {candidate.DrawnHeight:0.#} mm (mõõtkava ×1 on eeldatud: vaatel pole mõõte)")
                :$"suurus {candidate.SizeText}")+".";
        stats["main_view_choice"]=JsonSerializer.SerializeToElement(note);
        // The program's own note about the selection (the largest view was taken) is not true of the view the operator picked.
        if(stats.ContainsKey("selection_note"))
            stats["selection_note"]=JsonSerializer.SerializeToElement($"Leheraam eemaldatud. Põhivaate valis operaator (vaade {index+1}/{drawing.ViewCandidates.Count}, kontuur #{candidate.ContourId+1}); kirjanurk, külgvaated ja avade kandidaadid on eraldi. Kontrolli avade mõõte eelvaates.");
        if(stats.TryGetValue("warnings",out var list)&&list.ValueKind==JsonValueKind.Array&&(guess!=null||earlier!=null))
            stats["warnings"]=JsonSerializer.SerializeToElement(list.EnumerateArray().Select(w=>w.GetString()??"").Where(w=>w!=guess&&w!=earlier).Prepend(note).ToArray());
        return true;
    }

    /// <summary>Selection and scale of one candidate, without the statistics about a decision (the caller says whether this is one).</summary>
    internal static bool SelectCandidate(PreparedDrawing drawing,int index)
    {
        if(index<0||index>=drawing.ViewCandidates.Count)return false;
        var ids=drawing.ViewCandidates[index].SelectedIds.ToHashSet();
        foreach(var c in drawing.Contours)c.Selected=ids.Contains(c.Id);
        drawing.ActiveView=index;
        UpdateScale(drawing);
        return true;
    }

    /// <summary>Contours that surround at least four text anchors and hardly any dimension: the title block (kirjanurk).</summary>
    private static HashSet<PreparedContour> TitleBlocks(List<PreparedContour> contours,Dictionary<PreparedContour,Box> boxes,DrawingHints hints,
        Dictionary<PreparedContour,int> directDimensions,double maxArea)
    {
        var result=new HashSet<PreparedContour>();
        if(hints.TextAnchors.Count<4)return result;
        foreach(var c in contours)
        {
            if(c.Area>=maxArea)continue;
            var box=boxes[c];
            int texts=0;
            foreach(var a in hints.TextAnchors)
                if(box.Holds(a.X,a.Y,0)&&NestGeometry.Contains(c.Points,a)&&++texts>=4)break;
            if(texts>=4&&directDimensions.GetValueOrDefault(c)<=1)result.Add(c);
        }
        return result;
    }

    /// <summary>The principal view: among the contours inside the frame (title block excluded) those that carry dimensions - a dimension counts for
    /// the smallest contour whose box holds its anchor points, and for every contour around it - and of those the larger ones: the pool is
    /// every contour with at least half of the best dimension count (and two), the largest of the pool wins. A side view with a few more
    /// dimensions than the flat pattern does not win; a title block or a sheet cell without dimensions cannot. Of nearly coincident nested
    /// outlines the outer one is chosen. <see cref="MainView.Main"/> is null when no contour carries two dimensions.</summary>
    private static MainView DimensionAnchoredMain(List<PreparedContour> contours,Dictionary<PreparedContour,Box> boxes,Func<PreparedContour,PreparedContour,bool> contains,
        PreparedContour frame,DrawingHints hints)
    {
        var similar=new List<PreparedContour>();
        var large=new List<PreparedContour>();
        var inFrame=contours.Where(c=>contains(frame,c)).ToList();
        var direct=new Dictionary<PreparedContour,int>();
        var owner=new List<(PreparedContour Contour,DimensionEvidence Dimension)>();
        foreach(var d in hints.Dimensions)
        {
            PreparedContour? best=null;
            foreach(var c in inFrame)
            {
                var box=boxes[c];
                double pad=.01*Math.Max(box.Width,box.Height)+.5;
                if(d.Within((x,y)=>box.Holds(x,y,pad))&&(best==null||box.Area<boxes[best].Area))best=c;
            }
            if(best==null)continue;
            owner.Add((best,d));
            direct[best]=direct.GetValueOrDefault(best)+1;
        }
        var titles=TitleBlocks(inFrame,boxes,hints,direct,frame.Area*.35);
        var candidates=inFrame.Where(c=>!titles.Contains(c)&&c.Area<frame.Area*.8&&c.Area>frame.Area*.001).ToList();
        var score=new Dictionary<PreparedContour,int>();
        // The size that counts is the real one: a view drawn at 1:6 is a sixth of its width, a detail at 5:1 five times its width.
        var real=new Dictionary<PreparedContour,double>();
        foreach(var c in candidates)
        {
            var own=owner.Where(o=>o.Contour==c||(!titles.Contains(o.Contour)&&contains(c,o.Contour))).Select(o=>o.Dimension).ToList();
            score[c]=own.Count;
            var ratios=own.Select(o=>o.Ratio).Where(r=>double.IsFinite(r)&&r is >=.001 and <=1000).OrderBy(r=>r).ToList();
            double factor=ratios.Count==0?1:ratios[ratios.Count/2];
            real[c]=c.Area*factor*factor;
        }
        int best2=score.Count==0?0:score.Values.Max();
        if(best2<2)return new MainView(null,similar,large,score,titles);
        var pool=candidates.Where(c=>score[c]>=Math.Max(2,(best2+1)/2)).ToList();
        var top=pool.OrderByDescending(c=>real[c]).First();
        // A near-identical outline around the chosen one is the same view; the outer one is the part (an inner offset line is its alternative).
        while(true)
        {
            var outer=candidates.Where(c=>c!=top&&contains(c,top)&&top.Area/c.Area>.95).OrderByDescending(c=>c.Area).FirstOrDefault();
            if(outer==null)break;
            top=outer;
        }
        // Several dimensioned views of a similar size (a stack of three views of one part): the choice is a guess and the operator is told.
        double topReal=real.GetValueOrDefault(top,top.Area);
        similar=pool.Where(c=>c!=top&&!contains(top,c)&&!contains(c,top)&&real[c]>=topReal*.5).OrderByDescending(c=>real[c]).ToList();
        if(similar.Count>0)
        {
            // The picker lists every view the operator could mean, also a large one that carries no dimension of its own (the middle one of a stack of
            // three whose outer views are measured): it is a candidate with 0 dimensions, never the program's choice. Only when views compete at all.
            double factor=Math.Sqrt(topReal/Math.Max(top.Area,1e-9));
            var views=new List<PreparedContour>{top};
            views.AddRange(similar);
            foreach(var c in candidates.OrderByDescending(c=>c.Area))
            {
                if(views.Contains(c))continue;
                double size=score[c]>0?real[c]:c.Area*factor*factor;
                if(size>=topReal*.5&&views.All(v=>!contains(v,c)&&!contains(c,v))){views.Add(c);large.Add(c);}
            }
        }
        return new MainView(top,similar,large,score,titles);
    }

    /// <summary>What the dimensions say about the principal view: the view the program would take, the dimensioned views of a similar size that compete with it,
    /// the large views without dimensions that could also be meant, the number of dimensions of every candidate and the title blocks.</summary>
    private sealed record MainView(PreparedContour? Main,List<PreparedContour> Similar,List<PreparedContour> Large,Dictionary<PreparedContour,int> Dimensions,HashSet<PreparedContour> TitleBlocks);

    /// <summary>The scale of the contours that are selected now, from the hints the drawing carries; written into the statistics
    /// (dimension_scale…) and <see cref="PreparedDrawing.Scale"/>. Null when the drawing has no hints or nothing is selected.</summary>
    public static DwgScaleDecision? UpdateScale(PreparedDrawing drawing)
    {
        var decision=EvaluateScale(drawing,drawing.Contours.Where(c=>c.Selected).ToList());
        drawing.Scale=decision;
        if(decision==null)return null;
        var stats=drawing.Stats;
        stats["dimension_scale"]=JsonSerializer.SerializeToElement(decision.Scale);
        stats["dimension_scale_conflict"]=JsonSerializer.SerializeToElement(decision.State==DwgScaleState.Conflict);
        stats["dimension_scale_message"]=JsonSerializer.SerializeToElement(decision.Message);
        stats["dimension_scale_state"]=JsonSerializer.SerializeToElement(decision.State.ToString().ToLowerInvariant());
        stats["dimension_scale_evidence"]=JsonSerializer.SerializeToElement(decision.Evidence);
        stats["dimension_scale_warnings"]=JsonSerializer.SerializeToElement(decision.Warnings.Concat(decision.Notes).ToArray());
        stats["units_assumed_mm"]=JsonSerializer.SerializeToElement(decision.UnitsAssumedMm);
        stats["scale_fills_real_size"]=JsonSerializer.SerializeToElement(decision.FillsRealSize);
        stats["sheet_factor"]=JsonSerializer.SerializeToElement(decision.SheetFactor);
        stats["mass_note_kg"]=JsonSerializer.SerializeToElement(decision.MassKg);
        stats["mass_implied_thickness_mm"]=JsonSerializer.SerializeToElement(decision.ImpliedThicknessMm);
        return decision;
    }

    /// <summary>The scale of the given contours (a selection, or a view that could be selected) from the hints the drawing carries; nothing is written.
    /// Null when the drawing has no hints or no contour with an outline.</summary>
    private static DwgScaleDecision? EvaluateScale(PreparedDrawing drawing,IReadOnlyList<PreparedContour> contours)
    {
        var hints=drawing.Hints;
        var selected=contours.Where(c=>c.Points.Count>=3).ToList();
        if(hints==null||selected.Count==0)return null;
        var boxes=selected.Select(BoxOf).ToList();
        var union=new DwgScaleDecision.Box(boxes.Min(b=>b.MinX),boxes.Min(b=>b.MinY),boxes.Max(b=>b.MaxX),boxes.Max(b=>b.MaxY));
        // Net area: outlines minus the contours nested inside them (even depth adds, odd depth subtracts).
        // (only for a selection of reasonable size: the mass check is an extra and must not make a drawing of thousands of contours slow)
        double net=0;
        if(selected.Count<=300)
            foreach(var c in selected)
            {
                int depth=selected.Count(o=>o!=c&&o.Area>c.Area&&NestGeometry.Contains(o.Points,c.Points[0]));
                net+=depth%2==0?c.Area:-c.Area;
            }
        int insUnits=drawing.Stats.TryGetValue("ins_units",out var iu)&&iu.ValueKind==JsonValueKind.Number&&iu.TryGetInt32(out int units)?units:DxfUnitsDecision.Millimetres;
        return DwgScaleDecision.Evaluate(hints,union,Math.Max(net,0),insUnits,drawing.Sheet);
    }
}
