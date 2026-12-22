using FinestSteelCalculator.Infrastructure.Persistence;
using System.Collections.Immutable;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using FinestSteelCalculator.Core.Models;

namespace FinestSteelCalculator.App.Wpf.Services;

/// <summary>Offline OCR proposes source-space text; absence or uncertain reads never disable manual editing.</summary>
public sealed class DocumentOcrEngine
{
    private readonly DocumentProcessRunner runner;
    private readonly string runtimeRoot;
    private static readonly SemaphoreSlim serial=new(1,1);
    private static readonly DocumentProcessLimits Limits=new(TimeSpan.FromSeconds(20),1L<<30,8*1024*1024,64*1024);
    public DocumentOcrEngine(DocumentProcessRunner? runner=null,string? runtimeRoot=null)
    {this.runner=runner??new();this.runtimeRoot=Path.GetFullPath(runtimeRoot??Path.Combine(WorkspacePaths.Assets,"ImportTools","Ocr","tesseract-5.5.3","win-x64"));}

    public async Task<DocumentOcrResult> ReadAsync(DocumentAnalysisTile tile,DocumentDeadline deadline,CancellationToken ct)
    {
        DocumentOcrResult Empty(params string[] reasons)=>new(){RequestId=tile.RequestId,SourceId=tile.SourceId,PartId=tile.PartId,Revision=tile.Revision,SourceSha256=tile.SourceSha256,Reasons=[..reasons]};
        string? missing=Validate(tile);if(missing!=null)return Empty(missing);
        bool entered=false;var temporary=new List<string>();
        try
        {
            using var budget=new CancellationTokenSource(deadline.Remaining,deadline.Clock);
            using var stop=CancellationTokenSource.CreateLinkedTokenSource(ct,budget.Token);
            await serial.WaitAsync(stop.Token).ConfigureAwait(false);entered=true;
            var texts=new List<DocumentTextSpan>();
            foreach(int degrees in new[]{0,90,180,270})
            {
                if(stop.IsCancellationRequested||deadline.Remaining<=TimeSpan.Zero)return Empty(ct.IsCancellationRequested?"OCR_CANCELLED":"OCR_DEADLINE_EXCEEDED");
                DocumentAnalysisTile current=tile;
                if(degrees!=0)
                {
                    string path=Temporary(tile.ImagePath);temporary.Add(path);
                    var bitmap=Load(tile);var rotated=new TransformedBitmap(bitmap,new RotateTransform(degrees));Save(rotated,path);
                    Affine2D back=degrees switch{90=>new(0,-1,1,0,0,tile.NativeHeight),180=>new(-1,0,0,-1,tile.NativeWidth,tile.NativeHeight),_=>new(0,1,-1,0,tile.NativeWidth,0)};
                    current=tile with{ImagePath=path,NativeWidth=rotated.PixelWidth,NativeHeight=rotated.PixelHeight,TileToSource=back.Then(tile.TileToSource)};
                }
                var process=await runner.RunAsync(Start(current.ImagePath,11),Limits,deadline,stop.Token).ConfigureAwait(false);
                if(ct.IsCancellationRequested||deadline.Remaining<=TimeSpan.Zero)return Empty(ct.IsCancellationRequested?"OCR_CANCELLED":"OCR_DEADLINE_EXCEEDED");
                if(!process.Success)return Empty(ProcessReason(process));
                foreach(var span in ParseTsv(process.Stdout,current))
                {
                    int duplicate=texts.FindIndex(existing=>SameWord(existing,span));
                    if(duplicate<0)texts.Add(span);
                    else if(span.Confidence>texts[duplicate].Confidence)texts[duplicate]=span;
                    if(texts.Count>10000)return Empty("TEXT_SPAN_LIMIT: choose a smaller area");
                }
            }
            return Empty() with{Available=true,TextSpans=[..texts]};
        }
        catch(OperationCanceledException){return Empty(ct.IsCancellationRequested?"OCR_CANCELLED":"OCR_DEADLINE_EXCEEDED");}
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or FormatException or ArgumentException or InvalidOperationException or NotSupportedException or System.Runtime.InteropServices.COMException)
        {return Empty("OCR_UNAVAILABLE: "+ex.Message);}
        finally{foreach(string path in temporary)try{File.Delete(path);}catch(IOException){}if(entered)serial.Release();}
    }

    public async Task<DocumentTextVerification> VerifyNumberAsync(DocumentAnalysisTile tile,DocumentTextSpan token,DocumentDeadline deadline,CancellationToken ct)
    {
        DocumentTextVerification Empty(params string[] reasons)=>new(){RequestId=tile.RequestId,SourceId=tile.SourceId,PartId=tile.PartId,Revision=tile.Revision,SourceSha256=tile.SourceSha256,Reasons=[..reasons]};
        string? missing=Validate(tile);if(missing!=null)return Empty(missing);
        string? path=null;bool entered=false;
        try
        {
            if(token.Quad.Length!=4)return Empty("OCR_TOKEN_REGION_MISSING");
            using var budget=new CancellationTokenSource(deadline.Remaining,deadline.Clock);
            using var stop=CancellationTokenSource.CreateLinkedTokenSource(ct,budget.Token);
            await serial.WaitAsync(stop.Token).ConfigureAwait(false);entered=true;
            if(stop.IsCancellationRequested||deadline.Remaining<=TimeSpan.Zero)return Empty("OCR_DEADLINE_EXCEEDED");
            var points=token.Quad.Select(tile.SourceToTile.Map).ToArray();
            int x=Math.Max(0,(int)Math.Floor(points.Min(p=>p.X))-6),y=Math.Max(0,(int)Math.Floor(points.Min(p=>p.Y))-6);
            int x1=Math.Min(tile.NativeWidth,(int)Math.Ceiling(points.Max(p=>p.X))+6),y1=Math.Min(tile.NativeHeight,(int)Math.Ceiling(points.Max(p=>p.Y))+6);
            if(x1<=x||y1<=y)return Empty("OCR_TOKEN_REGION_INVALID");
            BitmapSource cropped=new CroppedBitmap(Load(tile),new Int32Rect(x,y,x1-x,y1-y));
            var cropToTile=new Affine2D(1,0,0,1,x,y);
            int rotation=((int)Math.Round(-Math.Atan2(points[1].Y-points[0].Y,points[1].X-points[0].X)*180/Math.PI/90)*90%360+360)%360;
            Affine2D verificationToCrop=rotation switch{90=>new(0,-1,1,0,0,y1-y),180=>new(-1,0,0,-1,x1-x,y1-y),270=>new(0,1,-1,0,x1-x,0),_=>Affine2D.Identity};
            if(rotation!=0)cropped=new TransformedBitmap(cropped,new RotateTransform(rotation));
            path=Temporary(tile.ImagePath);Save(cropped,path);
            var verificationTile=tile with{ImagePath=path,NativeWidth=cropped.PixelWidth,NativeHeight=cropped.PixelHeight,TileToSource=verificationToCrop.Then(cropToTile).Then(tile.TileToSource)};
            var process=await runner.RunAsync(Start(path,7),Limits,deadline,stop.Token).ConfigureAwait(false);
            if(ct.IsCancellationRequested||deadline.Remaining<=TimeSpan.Zero)return Empty(ct.IsCancellationRequested?"OCR_CANCELLED":"OCR_DEADLINE_EXCEEDED");
            if(!process.Success)return Empty(ProcessReason(process));
            // Parse in verification raster coordinates; keep its separate mapping to source.
            var spans=ParseTsv(process.Stdout,verificationTile with{TileToSource=Affine2D.Identity});
            if(spans.Length==0)return Empty("OCR_NO_VERIFICATION_TEXT");
            return Empty() with{Available=true,Text=string.Join(" ",spans.Select(s=>s.OriginalText)),Confidence=spans.Min(s=>s.Confidence),Quad=[new(0,0),new(verificationTile.NativeWidth,0),new(verificationTile.NativeWidth,verificationTile.NativeHeight),new(0,verificationTile.NativeHeight)],VerificationToSource=verificationTile.TileToSource};
        }
        catch(OperationCanceledException){return Empty(ct.IsCancellationRequested?"OCR_CANCELLED":"OCR_DEADLINE_EXCEEDED");}
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or FormatException or ArgumentException or InvalidOperationException or NotSupportedException or System.Runtime.InteropServices.COMException)
        {return Empty("OCR_VERIFICATION_UNAVAILABLE: "+ex.Message);}
        finally{if(path!=null)try{File.Delete(path);}catch(IOException){}if(entered)serial.Release();}
    }

    private string? Validate(DocumentAnalysisTile tile)
    {
        if(tile.NativeWidth<=0||tile.NativeHeight<=0||tile.NativeWidth>16384||tile.NativeHeight>16384||(long)tile.NativeWidth*tile.NativeHeight>16777216)return "ROI_PIXEL_LIMIT: choose a smaller area";
        if(!Path.IsPathFullyQualified(tile.ImagePath)||!File.Exists(tile.ImagePath))return "OCR_TILE_MISSING";
        foreach(string file in new[]{"tesseract.exe","tessdata/eng.traineddata","tessdata/est.traineddata"})if(!File.Exists(Path.Combine(runtimeRoot,file)))return "OCR_RUNTIME_MISSING: "+file;
        return null;
    }
    private ProcessStartInfo Start(string image,int psm)
    {
        var start=new ProcessStartInfo(Path.Combine(runtimeRoot,"tesseract.exe")){UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=runtimeRoot};
        foreach(string arg in new[]{image,"stdout","--tessdata-dir",Path.Combine(runtimeRoot,"tessdata"),"-l","eng+est","--oem","1","--psm",psm.ToString(CultureInfo.InvariantCulture),"tsv"})start.ArgumentList.Add(arg);
        start.Environment["OMP_THREAD_LIMIT"]="1";return start;
    }
    private static string ProcessReason(DocumentProcessResult p)=>p.Cancelled?"OCR_CANCELLED":p.TimedOut?"OCR_TIMEOUT":p.OutputLimitExceeded?"OCR_OUTPUT_LIMIT: choose a smaller area":p.InvalidUtf8?"OCR_INVALID_UTF8":p.Error??$"OCR_EXIT_{p.ExitCode}: {p.Stderr}";
    private static string Temporary(string image)=>Path.Combine(Path.GetDirectoryName(image)!,"ocr-"+Guid.NewGuid().ToString("N")+".png");
    private static BitmapSource Load(DocumentAnalysisTile tile)
    {
        using var stream=File.OpenRead(tile.ImagePath);var decoder=BitmapDecoder.Create(stream,BitmapCreateOptions.PreservePixelFormat,BitmapCacheOption.OnDemand);
        var frame=decoder.Frames[0];
        if(frame.PixelWidth!=tile.NativeWidth||frame.PixelHeight!=tile.NativeHeight)throw new FormatException("Tile dimensions differ from bounded analysis raster");
        int stride=checked((frame.PixelWidth*frame.Format.BitsPerPixel+7)/8);
        var pixels=new byte[checked(stride*frame.PixelHeight)];frame.CopyPixels(pixels,stride,0);
        var image=BitmapSource.Create(frame.PixelWidth,frame.PixelHeight,96,96,frame.Format,frame.Palette,pixels,stride);
        image.Freeze();return image;
    }
    private static void Save(BitmapSource bitmap,string path)
    {using var stream=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None);var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bitmap));encoder.Save(stream);}
    private static bool SameWord(DocumentTextSpan a,DocumentTextSpan b)
    {
        if(!string.Equals(a.OriginalText,b.OriginalText,StringComparison.OrdinalIgnoreCase))return false;
        double ax=a.Quad.Average(p=>p.X),ay=a.Quad.Average(p=>p.Y),bx=b.Quad.Average(p=>p.X),by=b.Quad.Average(p=>p.Y);
        double size=Math.Max(a.Quad.Max(p=>p.X)-a.Quad.Min(p=>p.X),a.Quad.Max(p=>p.Y)-a.Quad.Min(p=>p.Y));
        return Math.Abs(ax-bx)<=Math.Max(1,size*.35)&&Math.Abs(ay-by)<=Math.Max(1,size*.35);
    }
    public static ImmutableArray<DocumentTextSpan> ParseTsv(string tsv,DocumentAnalysisTile tile)
    {
        using var reader=new StringReader(tsv);
        const string header="level\tpage_num\tblock_num\tpar_num\tline_num\tword_num\tleft\ttop\twidth\theight\tconf\ttext";
        if(reader.ReadLine()?.TrimStart('\uFEFF')!=header)throw new FormatException("Invalid TSV header");
        var result=ImmutableArray.CreateBuilder<DocumentTextSpan>();string? line;int count=0;
        while((line=reader.ReadLine())!=null)
        {
            if(line.Length==0)continue;if(++count>100000)throw new FormatException("TSV row limit");
            string[] fields=line.Split('\t',12);if(fields.Length!=12)throw new FormatException("Invalid TSV row");
            var values=new int[10];for(int i=0;i<10;i++)if(!int.TryParse(fields[i],NumberStyles.Integer,CultureInfo.InvariantCulture,out values[i]))throw new FormatException("Invalid TSV integer");
            if(!double.TryParse(fields[10],NumberStyles.Float,CultureInfo.InvariantCulture,out double confidence)||!double.IsFinite(confidence)||confidence< -1||confidence>100)throw new FormatException("Invalid TSV confidence");
            if(values[0]!=5||string.IsNullOrWhiteSpace(fields[11]))continue;
            int x=values[6],y=values[7],w=values[8],h=values[9];
            if(x<0||y<0||w<=0||h<=0||(long)x+w>tile.NativeWidth||(long)y+h>tile.NativeHeight)throw new FormatException("TSV word box outside raster");
            if(result.Count>=10000)throw new FormatException("TSV text span limit");
            result.Add(new(){Id=$"ocr-{Guid.NewGuid():N}",OriginalText=fields[11],Origin=DocumentOrigin.Ocr,Confidence=confidence<0?null:confidence,Quad=[..new[]{new Point2D(x,y),new Point2D(x+w,y),new Point2D(x+w,y+h),new Point2D(x,y+h)}.Select(tile.TileToSource.Map)]});
        }
        return result.ToImmutable();
    }
}
