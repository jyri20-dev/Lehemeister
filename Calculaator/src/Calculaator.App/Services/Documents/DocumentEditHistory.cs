using FinestSteelCalculator.Core.Models;

namespace FinestSteelCalculator.App.Wpf.Services;

/// <summary>Immutable record graphs are deep snapshots: every reachable collection is immutable.</summary>
public sealed class DocumentEditHistory
{
    internal sealed record Snapshot(DocumentPartDraft Draft, DocumentAnalysisResult? Analysis);
    readonly Stack<Snapshot> undo = new();
    readonly Stack<Snapshot> redo = new();
    public bool CanUndo => undo.Count > 0;
    public bool CanRedo => redo.Count > 0;
    internal void Push(Snapshot current) { undo.Push(current); redo.Clear(); }
    internal Snapshot? Undo(Snapshot current)
    {
        if (!CanUndo) return null;
        redo.Push(current); return undo.Pop();
    }
    internal Snapshot? Redo(Snapshot current)
    {
        if (!CanRedo) return null;
        undo.Push(current); return redo.Pop();
    }
}
