using System;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using ImgToText.Services;
using Xunit;

namespace STAR.Tests;

[CollectionDefinition("CwdSequential", DisableParallelization = true)]
public class CwdSequentialCollection { }

[Collection("CwdSequential")]
public class DocumentExportTests
{
    [Fact]
    public void BuildTextPdf_ProducesValidHeaderLengthsAndXrefOffsets()
    {
        var sample = "STAR MULTIMEDIA PDF Test (parens) \\backslash\\\n" + new string('A', 120) + "\nLine 3";
        var bytes = PdfDocumentBuilder.BuildTextPdf(sample);
        var ascii = Encoding.ASCII.GetString(bytes);

        Assert.StartsWith("%PDF-1.4\n", ascii);
        Assert.Contains("%%EOF", ascii);

        // Verify declared /Length matches exact stream byte length.
        var matches = Regex.Matches(ascii, @"<< /Length (\d+) >>\nstream\n(.*?)\nendstream", RegexOptions.Singleline);
        Assert.NotEmpty(matches);
        foreach (Match m in matches)
        {
            var declared = int.Parse(m.Groups[1].Value);
            var actual = Encoding.ASCII.GetByteCount(m.Groups[2].Value) + 1; // +1 for trailing '\n'
            Assert.Equal(declared, actual);
        }

        // Verify startxref and every object byte offset.
        var startXrefMatch = Regex.Match(ascii, @"startxref\n(\d+)\n%%EOF");
        Assert.True(startXrefMatch.Success);
        var xrefPos = int.Parse(startXrefMatch.Groups[1].Value);
        Assert.Equal("xref\n", ascii.Substring(xrefPos, 5));

        var xrefLines = ascii[xrefPos..].Split('\n');
        var objCount = int.Parse(xrefLines[1].Split(' ')[1]);
        for (var id = 1; id < objCount; id++)
        {
            var entry = xrefLines[2 + id];
            var offset = int.Parse(entry[..10]);
            Assert.StartsWith($"{id} 0 obj\n", ascii[offset..]);
        }
    }

    [Fact]
    public void SaveTextAsDocx_CreatesValidOoxmlZipInWwwrootUploads()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), $"star-docx-test-{Guid.NewGuid():N}");
        var tessDir = Path.Combine(tempRoot, "tessdata");
        Directory.CreateDirectory(tessDir);

        var previousCwd = Directory.GetCurrentDirectory();
        Directory.SetCurrentDirectory(tempRoot);
        try
        {
            using var service = new ImageTextService(tessDir);
            var res = service.SaveTextAsDocx("Hello STAR MULTIMEDIA DOCX 2026");

            Assert.True(res.Success);
            Assert.DoesNotContain(Path.DirectorySeparatorChar.ToString(), res.FilePath);
            var savedPath = Path.Combine(tempRoot, "wwwroot", "uploads", res.FilePath);
            Assert.True(File.Exists(savedPath));

            using var archive = ZipFile.OpenRead(savedPath);
            var docEntry = archive.GetEntry("word/document.xml");
            Assert.NotNull(docEntry);
            using var reader = new StreamReader(docEntry!.Open(), Encoding.UTF8);
            var xml = reader.ReadToEnd();
            Assert.Contains("Hello STAR MULTIMEDIA DOCX 2026", xml);
        }
        finally
        {
            Directory.SetCurrentDirectory(previousCwd);
            if (Directory.Exists(tempRoot))
                Directory.Delete(tempRoot, recursive: true);
        }
    }
}
