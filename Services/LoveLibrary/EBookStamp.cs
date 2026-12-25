using System.Collections.Concurrent;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;

namespace RotationDating.Web.Services.LoveLibrary;

// 산 사람마다 쪽 아래에 주문 표시를 넣은 PDF를 만들어요. 한 번 만든 파일은 임시 폴더에서 다시 써요
public class EBookStamp(ILogger<EBookStamp> logger)
{
    private static readonly ConcurrentDictionary<string, SemaphoreSlim> Locks = new();

    // 한꺼번에 많이 만들면 메모리가 모자라서 둘씩만
    private static readonly SemaphoreSlim Workers = new(2, 2);

    // 글꼴 파일 없이 넣으려고 영문·숫자만 써요
    public async Task<string?> MakeAsync(string source, string mark)
    {
        mark = new string(mark.Where(c => c is >= ' ' and <= '~' and not ('(' or ')' or '\\')).ToArray());
        var id = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
            $"{source}|{File.GetLastWriteTimeUtc(source).Ticks}|{mark}")))[..32];
        var dir = Path.Combine(Path.GetTempPath(), "love-ebooks");
        var target = Path.Combine(dir, id + ".pdf");
        var gate = Locks.GetOrAdd(id, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync();
        try
        {
            if (File.Exists(target))
                return target;
            Directory.CreateDirectory(dir);
            var temp = target + ".tmp";
            await Workers.WaitAsync();
            try
            {
                Clean(dir);
                await Task.Run(() => Write(source, temp, mark));
            }
            finally
            {
                Workers.Release();
            }
            File.Move(temp, target, overwrite: true);
            return target;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "구매자 표시를 넣지 못했어요");
            return null;
        }
        finally
        {
            gate.Release();
        }
    }

    // 만든 지 6시간 지난 파일은 지워요. 필요하면 1초쯤이면 다시 만들어요
    private static void Clean(string dir)
    {
        foreach (var old in new DirectoryInfo(dir).GetFiles("*.pdf").Where(f => f.LastWriteTimeUtc < DateTime.UtcNow.AddHours(-6)))
        {
            try { old.Delete(); } catch (IOException) { /* 누가 읽는 중이면 다음에 */ }
        }
    }

    private static void Write(string source, string target, string mark)
    {
        using var pdf = PdfReader.Open(source, PdfDocumentOpenMode.Modify);
        var font = new PdfDictionary(pdf);
        font.Elements.SetName("/Type", "/Font");
        font.Elements.SetName("/Subtype", "/Type1");
        font.Elements.SetName("/BaseFont", "/Helvetica");
        pdf.Internals.AddObject(font);
        foreach (var page in pdf.Pages)
        {
            var resources = page.Elements.GetDictionary("/Resources");
            if (resources is null)
                page.Elements["/Resources"] = resources = new PdfDictionary(pdf);
            var fonts = resources.Elements.GetDictionary("/Font");
            if (fonts is null)
                resources.Elements["/Font"] = fonts = new PdfDictionary(pdf);
            fonts.Elements["/SbMark"] = font.Reference;

            // 원래 내용의 좌표 변환이 표시에 영향을 주지 않게 감싸요
            page.Contents.PrependContent().CreateStream("q\n"u8.ToArray());
            var x = (page.Width.Point - mark.Length * 3.3) / 2;
            page.Contents.AppendContent().CreateStream(Encoding.ASCII.GetBytes(string.Create(CultureInfo.InvariantCulture,
                $"\nQ\nq BT /SbMark 6.5 Tf 0.55 g {x:0.##} 12 Td ({mark}) Tj ET Q\n")));
        }
        pdf.Save(target);
    }
}
