using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace ImgToText.Services
{
    /// <summary>
    /// Minimal dependency-free PDF 1.4 text document builder with accurate byte-counted
    /// stream lengths and xref offsets (replaces the previous hardcoded/corrupt template).
    /// </summary>
    public static class PdfDocumentBuilder
    {
        private const int PageWidth = 612;
        private const int PageHeight = 792;
        private const int MarginX = 54;
        private const int MarginTop = 740;
        private const int MarginBottom = 54;
        private const int FontSize = 11;
        private const int LineHeight = 14;
        private const int MaxCharsPerLine = 88;

        public static byte[] BuildTextPdf(string text)
        {
            var lines = WrapText(text ?? string.Empty, MaxCharsPerLine);
            var linesPerPage = Math.Max(1, (MarginTop - MarginBottom) / LineHeight);
            var pages = new List<List<string>>();

            for (var i = 0; i < lines.Count; i += linesPerPage)
            {
                pages.Add(lines.GetRange(i, Math.Min(linesPerPage, lines.Count - i)));
            }
            if (pages.Count == 0)
            {
                pages.Add(new List<string> { string.Empty });
            }

            // Object numbering: 1=Catalog, 2=Pages, 3=Font, then pairs (Page, Content) per page.
            var totalObjects = 3 + (pages.Count * 2);
            var offsets = new long[totalObjects + 1];

            using var ms = new MemoryStream();
            void WriteAscii(string s)
            {
                var bytes = Encoding.ASCII.GetBytes(s);
                ms.Write(bytes, 0, bytes.Length);
            }

            void WriteObject(int id, Action writeBody)
            {
                offsets[id] = ms.Position;
                WriteAscii($"{id} 0 obj\n");
                writeBody();
                WriteAscii("\nendobj\n");
            }

            // Header with binary comment marker per PDF spec.
            WriteAscii("%PDF-1.4\n%\xE2\xE3\xCF\xD3\n");

            WriteObject(1, () => WriteAscii("<< /Type /Catalog /Pages 2 0 R >>"));

            var kidsRefs = new StringBuilder();
            for (var p = 0; p < pages.Count; p++)
            {
                if (p > 0) kidsRefs.Append(' ');
                kidsRefs.Append(4 + (p * 2)).Append(" 0 R");
            }
            WriteObject(2, () => WriteAscii($"<< /Type /Pages /Kids [{kidsRefs}] /Count {pages.Count} >>"));

            WriteObject(3, () => WriteAscii("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>"));

            for (var p = 0; p < pages.Count; p++)
            {
                var pageObjId = 4 + (p * 2);
                var contentObjId = pageObjId + 1;

                var streamBuilder = new StringBuilder();
                streamBuilder.Append("BT\n");
                streamBuilder.Append($"/F1 {FontSize} Tf\n");
                streamBuilder.Append($"{LineHeight} TL\n");
                streamBuilder.Append($"{MarginX} {MarginTop} Td\n");
                foreach (var line in pages[p])
                {
                    streamBuilder.Append('(').Append(EscapePdfLiteral(line)).Append(") Tj\nT*\n");
                }
                streamBuilder.Append("ET\n");
                var streamBytes = Encoding.ASCII.GetBytes(streamBuilder.ToString());

                WriteObject(pageObjId, () => WriteAscii(
                    $"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {PageWidth} {PageHeight}] " +
                    $"/Resources << /Font << /F1 3 0 R >> >> /Contents {contentObjId} 0 R >>"));

                WriteObject(contentObjId, () =>
                {
                    WriteAscii($"<< /Length {streamBytes.Length} >>\nstream\n");
                    ms.Write(streamBytes, 0, streamBytes.Length);
                    WriteAscii("endstream");
                });
            }

            var xrefOffset = ms.Position;
            WriteAscii($"xref\n0 {totalObjects + 1}\n");
            WriteAscii("0000000000 65535 f \n");
            for (var id = 1; id <= totalObjects; id++)
            {
                WriteAscii(offsets[id].ToString("D10", CultureInfo.InvariantCulture) + " 00000 n \n");
            }

            WriteAscii($"trailer\n<< /Size {totalObjects + 1} /Root 1 0 R >>\nstartxref\n{xrefOffset}\n%%EOF\n");
            return ms.ToArray();
        }

        private static List<string> WrapText(string text, int maxChars)
        {
            var result = new List<string>();
            var normalized = text.Replace("\r\n", "\n").Replace('\r', '\n');
            foreach (var rawLine in normalized.Split('\n'))
            {
                var line = SanitizeToAscii(rawLine);
                if (line.Length <= maxChars)
                {
                    result.Add(line);
                    continue;
                }

                var start = 0;
                while (start < line.Length)
                {
                    var remaining = line.Length - start;
                    if (remaining <= maxChars)
                    {
                        result.Add(line[start..]);
                        break;
                    }

                    var breakAt = line.LastIndexOf(' ', start + maxChars, maxChars);
                    if (breakAt <= start)
                    {
                        breakAt = start + maxChars;
                        result.Add(line[start..breakAt]);
                        start = breakAt;
                    }
                    else
                    {
                        result.Add(line[start..breakAt]);
                        start = breakAt + 1;
                    }
                }
            }
            return result;
        }

        private static string SanitizeToAscii(string input)
        {
            var sb = new StringBuilder(input.Length);
            foreach (var ch in input)
            {
                if (ch == '\t') sb.Append("    ");
                else if (ch >= 32 && ch <= 126) sb.Append(ch);
                else sb.Append('?');
            }
            return sb.ToString();
        }

        private static string EscapePdfLiteral(string input)
        {
            return input
                .Replace("\\", "\\\\")
                .Replace("(", "\\(")
                .Replace(")", "\\)");
        }
    }
}
