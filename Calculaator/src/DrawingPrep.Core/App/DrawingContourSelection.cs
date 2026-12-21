using System.Globalization;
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

    /// <param name="language">The language of the texts that are written into the statistics (<see cref="DwgTexts"/>); null = the language of the interface.</param>
    /// <param name="guessWithoutFrame">2.7.29: the drawing has no paper frame that could be recognised and "all contours" does not make parts (the contours cross or touch each other):
    /// the principal view is chosen without a frame (the dimensioned view, otherwise the largest outer contour), the other outer contours are left unselected and, when
    /// they are about as large, offered as views to choose between. The result is a guess and is marked as one (statistics <c>selection_guess</c>). Without the flag nothing changes:
    /// no frame means no selection (false).</param>
    public static bool Apply(PreparedDrawing drawing, DrawingHints? hints, string? language=null, bool guessWithoutFrame=false)
    {
        language??=DwgTexts.Language;
        var contours=drawing.Contours;
        if(contours.Count<(guessWithoutFrame?1:4))return false;
        var boxes=contours.ToDictionary(c=>c,BoxOf);
        double Width(PreparedContour c)=>boxes[c].Width;
        double Height(PreparedContour c)=>boxes[c].Height;
        // Use the same boundary-aware containment as part assembly; touching hole alternatives still require review.

        bool Contains(PreparedContour a,PreparedContour b)=>boxes[a].Holds(boxes[b],1e-6)&&DrawingContours.RingInside(a.Points,b.Points);
        var frame=contours.Count<4?null:contours.OrderByDescending(c=>c.Area).FirstOrDefault(c=>
            Width(c)>200&&Height(c)>150&&c.Area/(Width(c)*Height(c))>.98
            &&Math.Abs(Math.Max(Width(c),Height(c))/Math.Min(Width(c),Height(c))-Math.Sqrt(2))<.04
            &&contours.Count(o=>o!=c&&Contains(c,o))>=3);
        bool unframed=false, relaxedFrame=false;
        double titleLimit;
        if(frame==null&&guessWithoutFrame&&contours.Count>=4)
        {
            // The usual A-series frame (the proportion of a sheet ±.04, wider than 200 and higher than 150) was not found, and the contours of the whole drawing do not make parts. Sheets with a binding
            // margin are 277 × 190 (A4) or 554 × 380 (A3): proportion 1.46, and a drawing at a smaller scale has a frame under 200. A frame of those is the outermost rectangle of the drawing
            // that has a view (not only holes) inside it. Of 899 real drawings without a frame found, 248 had such a rectangle, and the guess took the sheet itself for the part.
            double ux0=boxes.Values.Min(b=>b.MinX),uy0=boxes.Values.Min(b=>b.MinY),ux1=boxes.Values.Max(b=>b.MaxX),uy1=boxes.Values.Max(b=>b.MaxY);
            frame=contours.OrderByDescending(c=>c.Area).FirstOrDefault(c=>
            {
                double w=Width(c),h=Height(c);
                if(w<=0||h<=0||c.Area/(w*h)<=.98)return false;
                double aspect=Math.Max(w,h)/Math.Min(w,h);
                if(aspect<1.34||aspect>1.5||w<.9*(ux1-ux0)||h<.9*(uy1-uy0))return false;
                var inside=contours.Where(o=>o!=c&&Contains(c,o)).ToList();
                return inside.Count>=3&&inside.Any(o=>o.Area>.03*c.Area);
            });
            relaxedFrame=frame!=null;
        }
        if(frame==null)
        {
            if(!guessWithoutFrame)return false;
            // No sheet: the frame is imagined around all contours (a little larger than their box, so that none of them lies on its edge); its area is a multiple of theirs, so that the
            // thresholds that compare a view with the sheet (a view is smaller than .8 of the sheet, larger than .001 of it) do not turn the whole drawing into "the sheet".
            double minX=boxes.Values.Min(b=>b.MinX),minY=boxes.Values.Min(b=>b.MinY),maxX=boxes.Values.Max(b=>b.MaxX),maxY=boxes.Values.Max(b=>b.MaxY);
            double pad=.02*Math.Max(maxX-minX,maxY-minY)+1;
            frame=new PreparedContour
            {
                Id=-1,Parent=-1,Selected=false,
                Points=new List<Point2D>{new(minX-pad,minY-pad),new(maxX+pad,minY-pad),new(maxX+pad,maxY+pad),new(minX-pad,maxY+pad)}
            };
            double union=(maxX-minX)*(maxY-minY);
            frame.Area=Math.Max(union,1e-9)*4;
            boxes[frame]=BoxOf(frame);
            unframed=true;
            titleLimit=Math.Max(union,1e-9)*.3;
        }
        else titleLimit=frame.Area*.35;
        // A paper frame is removed, rather than left available to "select all" as a part. (An imagined frame was never among the contours.)
        if(!unframed)
        {
            contours.Remove(frame);
            drawing.Sheet=(Width(frame),Height(frame));
        }
        PreparedContour? main=null;
        MainView? choice=null;
        string basis="area";
        if(hints!=null&&hints.Dimensions.Count>0)
        {
            choice=DimensionAnchoredMain(contours,boxes,Contains,frame,hints,titleLimit);
            main=choice.Main;
            if(main!=null)basis="dimensions";
            foreach(var tb in choice.TitleBlocks)drawing.TitleBlocks.Add(tb.Id);
        }
        if(main==null)
        {
            var titles=hints==null?new HashSet<PreparedContour>():TitleBlocks(contours,boxes,hints,new Dictionary<PreparedContour,int>(),titleLimit);
            foreach(var tb in titles)drawing.TitleBlocks.Add(tb.Id);
            main=contours.Where(c=>!titles.Contains(c)&&Contains(frame,c)&&c.Area<frame.Area*.8&&c.Area>frame.Area*.01)
                .OrderByDescending(c=>c.Area).FirstOrDefault();
            // Without a sheet the view is simply the largest outer contour (the title block excluded); nothing is "too small" to be the part.
            if(main==null&&unframed)main=contours.Where(c=>!titles.Contains(c)).OrderByDescending(c=>c.Area).FirstOrDefault()??contours.OrderByDescending(c=>c.Area).First();
        }
        if(main==null){if(!unframed){contours.Insert(0,frame);drawing.Sheet=null;}return false;}
        // A view as the part it would make: the outline and its holes. Almost coincident nested outlines are an alternative outline, not a hole
        // occupying the whole part. Concentric circles on a technical drawing can describe several machining diameters: the innermost candidate
        // is kept and the interpretation is left to the operator's review.
        (List<PreparedContour> Selected,int Holes) SelectView(PreparedContour view)
        {
            var inside=contours.Where(c=>c!=view&&Contains(view,c)).ToList();
            var holes=inside.Except(inside.Where(c=>c.Area/view.Area>.95)).ToList();
            if(holes.Any(hole=>holes.Any(other=>other!=hole&&other.Area<hole.Area&&Contains(hole,other)&&DrawingContours.RingBoundariesTouch(hole.Points,other.Points))))
                DrawingGeometryConfidence.MarkBoundaryAmbiguity(drawing);
            var chosenHoles=holes.Where(hole=>!holes.Any(other=>other!=hole&&other.Area<hole.Area&&Contains(hole,other))).ToList();
            var selected=new List<PreparedContour>{view};
            selected.AddRange(chosenHoles);
            return (selected,chosenHoles.Count);
        }
        foreach(var c in contours)c.Selected=false;
        foreach(var c in SelectView(main).Selected)c.Selected=true;
        drawing.Stats["selection_note"]=JsonSerializer.SerializeToElement(DwgTexts.T(unframed?(basis=="dimensions"?DwgTexts.SelectionNoteNoFrameDimensions:DwgTexts.SelectionNoteNoFrameArea)
            :basis=="dimensions"?DwgTexts.SelectionNoteDimensions:DwgTexts.SelectionNoteArea,language));
        drawing.Stats["main_view_basis"]=JsonSerializer.SerializeToElement(basis);
        if(relaxedFrame)
        {
            drawing.Stats["selection_guess"]=JsonSerializer.SerializeToElement(true);
            drawing.Stats["selection_note"]=JsonSerializer.SerializeToElement(DwgTexts.T(DwgTexts.SelectionNoteRelaxedFrame,language));
        }
        if(unframed)
        {
            // The program has guessed which outer contour is the part: the row says so (yellow) and "Märgi kõik kasutatavad" leaves it for the operator to tick.
            drawing.Stats["selection_guess"]=JsonSerializer.SerializeToElement(true);
            if(basis=="area")
            {
                // Without dimensions the other outer contours of a similar size could be the part just as well: they are offered as views to choose between.
                var rivals=contours.Where(c=>c!=main&&!drawing.TitleBlocks.Contains(c.Id)&&c.Area>=main.Area*.5&&!Contains(c,main)&&!Contains(main,c)
                    &&!contours.Any(o=>o!=c&&o.Area>c.Area&&Contains(o,c))).OrderByDescending(c=>c.Area).ToList();
                if(rivals.Count>0)choice=new MainView(main,rivals,new List<PreparedContour>(),new Dictionary<PreparedContour,int>(),new HashSet<PreparedContour>());
            }
        }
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
                    Recommended=view==main,Scale=EvaluateScale(drawing,made.Selected,language)
                });
            }
            drawing.ActiveView=views.IndexOf(main);
            string Size(ViewCandidate v)=>FormattableString.Invariant($"#{v.ContourId+1} {v.DrawnWidth:0.##} × {v.DrawnHeight:0.##}");
            var all=drawing.ViewCandidates;
            // The candidates are listed by drawn size, but the program's pick is the largest by real size: with different scales those two are not the same
            // view, so the pick says its real size (when its own dimensions measure one) and what "largest" means.
            var picked=all[drawing.ActiveView];
            string pickedSize=Size(picked)+(picked.ScaleFactor>0?DwgTexts.Fmt(DwgTexts.PickedReal,language,picked.RealWidth.ToString("0.##",CultureInfo.InvariantCulture),picked.RealHeight.ToString("0.##",CultureInfo.InvariantCulture)):"");
            drawing.Stats["main_view_alternatives"]=JsonSerializer.SerializeToElement(choice.Similar.Select(c=>c.Id).ToArray());
            drawing.Stats["main_view_warning"]=JsonSerializer.SerializeToElement(DwgTexts.Fmt(DwgTexts.MainViewWarning,language,all.Count,string.Join(", ",all.Select(Size)),pickedSize));
        }
        if(!unframed)drawing.Stats["frame_removed"]=JsonSerializer.SerializeToElement(true);
        return true;
    }

    /// <summary>The operator's decision between the similar views of a drawing (<see cref="PreparedDrawing.ViewCandidates"/>): the contours of the chosen view
    /// become the selection, the scale is worked out again from that view's own dimensions and the program's guess (statistics main_view_warning) is
    /// replaced by the decision (main_view_choice). False when there is no such candidate.</summary>
    public static bool ChooseView(PreparedDrawing drawing,int index,string? language=null)
    {
        language??=DwgTexts.Language;
        if(!SelectCandidate(drawing,index,language))return false;
        drawing.ViewChosenByOperator=true;
        var candidate=drawing.ViewCandidates[index];
        var stats=drawing.Stats;
        // the program's guess and an earlier decision of the operator both give way to this one
        string? guess=stats.TryGetValue("main_view_warning",out var warning)?warning.GetString():null;
        string? earlier=stats.TryGetValue("main_view_choice",out var previous)?previous.GetString():null;
        stats.Remove("main_view_warning");
        stats.Remove("selection_guess");      // the operator's choice replaces the program's guess
        string note=candidate.ScaleFactor>0?DwgTexts.Fmt(DwgTexts.ChoiceReal,language,index+1,drawing.ViewCandidates.Count,candidate.ContourId+1,candidate.SizeTextIn(language))
            :candidate.ScaleAssumed?DwgTexts.Fmt(DwgTexts.ChoiceAssumed,language,index+1,drawing.ViewCandidates.Count,candidate.ContourId+1,
                candidate.DrawnWidth.ToString("0.#",CultureInfo.InvariantCulture),candidate.DrawnHeight.ToString("0.#",CultureInfo.InvariantCulture))
            :DwgTexts.Fmt(DwgTexts.ChoiceUnknown,language,index+1,drawing.ViewCandidates.Count,candidate.ContourId+1,candidate.SizeTextIn(language));
        stats["main_view_choice"]=JsonSerializer.SerializeToElement(note);
        // The program's own note about the selection (the largest view was taken) is not true of the view the operator picked.
        if(stats.ContainsKey("selection_note"))
            stats["selection_note"]=JsonSerializer.SerializeToElement(DwgTexts.Fmt(DwgTexts.SelectionNoteOperator,language,index+1,drawing.ViewCandidates.Count,candidate.ContourId+1));
        if(stats.TryGetValue("warnings",out var list)&&list.ValueKind==JsonValueKind.Array&&(guess!=null||earlier!=null))
            stats["warnings"]=JsonSerializer.SerializeToElement(list.EnumerateArray().Select(w=>w.GetString()??"").Where(w=>w!=guess&&w!=earlier).Prepend(note).ToArray());
        return true;
    }

    /// <summary>Selection and scale of one candidate, without the statistics about a decision (the caller says whether this is one).</summary>
    public static bool SelectCandidate(PreparedDrawing drawing,int index,string? language=null)
    {
        if(index<0||index>=drawing.ViewCandidates.Count)return false;
        var ids=drawing.ViewCandidates[index].SelectedIds.ToHashSet();
        foreach(var c in drawing.Contours)c.Selected=ids.Contains(c.Id);
        drawing.ActiveView=index;
        UpdateScale(drawing,language);
        return true;
    }

    /// <summary>2.7.31 (Jüri 21.10, vastus 17): a drawing without a paper frame keeps all its contours selected, and a title block drawn as a closed rectangle would be a part.
    /// The selected outer contours that surround at least four texts and at most one dimension are deselected as title blocks, as long as another selected outer contour
    /// stays. Returns how many were deselected; the row is orange anyway, so the operator sees the contours before confirming.</summary>
    public static int DeselectTitleBlocks(PreparedDrawing drawing)
    {
        var hints=drawing.Hints;
        var selected=drawing.Contours.Where(c=>c.Selected&&c.Points.Count>=3).ToList();
        if(hints==null||selected.Count<2)return 0;
        var boxes=selected.ToDictionary(c=>c,BoxOf);
        var outer=selected.Where(c=>!selected.Any(o=>o!=c&&o.Area>c.Area&&boxes[o].Holds(boxes[c],1e-6)&&DrawingContours.RingInside(o.Points,c.Points))).ToList();
        if(outer.Count<2)return 0;
        var dimensions=outer.ToDictionary(c=>c,c=>hints.Dimensions.Count(d=>d.Within((x,y)=>boxes[c].Holds(x,y,0))));
        var titles=TitleBlocks(outer,boxes,hints,dimensions,double.PositiveInfinity);
        if(titles.Count==0||titles.Count>=outer.Count)return 0;
        foreach(var title in titles)
        {
            // the title block and everything inside it (its cells, a logo)
            foreach(var c in selected.Where(c=>c==title||(boxes[title].Holds(boxes[c],1e-6)&&DrawingContours.RingInside(title.Points,c.Points))))c.Selected=false;
            drawing.TitleBlocks.Add(title.Id);
        }
        return titles.Count;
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
        PreparedContour frame,DrawingHints hints,double titleLimit)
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
        var titles=TitleBlocks(inFrame,boxes,hints,direct,titleLimit);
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
    public static DwgScaleDecision? UpdateScale(PreparedDrawing drawing,string? language=null)
    {
        var decision=EvaluateScale(drawing,drawing.Contours.Where(c=>c.Selected).ToList(),language);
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
        stats["unit_proposed"]=JsonSerializer.SerializeToElement(decision.UnitProposed);
        stats["scale_fills_real_size"]=JsonSerializer.SerializeToElement(decision.FillsRealSize);
        stats["sheet_factor"]=JsonSerializer.SerializeToElement(decision.SheetFactor);
        stats["mass_note_kg"]=JsonSerializer.SerializeToElement(decision.MassKg);
        stats["mass_implied_thickness_mm"]=JsonSerializer.SerializeToElement(decision.ImpliedThicknessMm);
        return decision;
    }

    /// <summary>The scale of the given contours (a selection, or a view that could be selected) from the hints the drawing carries; nothing is written.
    /// Null when the drawing has no hints or no contour with an outline.</summary>
    private static DwgScaleDecision? EvaluateScale(PreparedDrawing drawing,IReadOnlyList<PreparedContour> contours,string? language=null)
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
        return DwgScaleDecision.Evaluate(hints,union,Math.Max(net,0),insUnits,drawing.Sheet,language);
    }
}
