using FinestSteelCalculator.Core.Models;

static class DocumentChecks
{
    public static int Run()
    {
        int passed = 0, failed = 0;
        void Check(bool ok, string name) { if (ok) passed++; else failed++; Console.WriteLine((ok ? "PASS: " : "FAIL: ") + name); }
        try
        {
            DocumentCoordinateChecks.Run(Check);
            DocumentDraftChecks.Run(Check);
            DocumentMetadataChecks.Run(Check);
            DocumentGeometryChecks.Run(Check);
            DocumentScaleChecks.Run(Check);
            DocumentExportChecks.Run(Check);
            Console.WriteLine($"Document checks: {passed} passed, {failed} failed.");
            return failed == 0 ? 0 : 1;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); Console.WriteLine($"Document checks: {passed} passed, 1 failed."); return 1; }
    }
}
