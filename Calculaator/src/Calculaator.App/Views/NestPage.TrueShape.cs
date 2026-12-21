using FinestSteelCalculator.Core.Models;
using System.Windows;

namespace FinestSteelCalculator.App.Wpf.Views;

public partial class NestPage
{
    /// <summary>Sheet millimetres (Y up) → canvas pixels (Y down). Uniform scale only; never distorts geometry.</summary>
    private Point ToCanvasPoint(Point2D sheetMm, double sheetHeight)
        => new(RulerSize + 8 + sheetMm.X * _scale, RulerSize + 8 + (sheetHeight - sheetMm.Y) * _scale);
}
