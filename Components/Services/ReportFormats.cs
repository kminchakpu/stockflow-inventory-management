using System.Globalization;
using System.IO.Compression;
using System.Text;

namespace StockFlow.Components.Services;

internal static class SpreadsheetFile
{
    public static byte[] Create(IReadOnlyList<(string Name, IReadOnlyList<string[]> Rows)> sheets)
    {
        using var stream = new MemoryStream();
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            Write(archive, "[Content_Types].xml", ContentTypes(sheets.Count));
            Write(archive, "_rels/.rels",
                """
                <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
                <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
                  <Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="xl/workbook.xml"/>
                </Relationships>
                """);
            Write(archive, "xl/workbook.xml", Workbook(sheets));
            Write(archive, "xl/_rels/workbook.xml.rels", WorkbookRels(sheets.Count));
            Write(archive, "xl/styles.xml",
                """
                <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
                <styleSheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main">
                  <fonts count="2">
                    <font><sz val="11"/><name val="Calibri"/></font>
                    <font><b/><sz val="11"/><name val="Calibri"/></font>
                  </fonts>
                  <fills count="2">
                    <fill><patternFill patternType="none"/></fill>
                    <fill><patternFill patternType="gray125"/></fill>
                  </fills>
                  <borders count="1"><border><left/><right/><top/><bottom/><diagonal/></border></borders>
                  <cellStyleXfs count="1"><xf numFmtId="0" fontId="0" fillId="0" borderId="0"/></cellStyleXfs>
                  <cellXfs count="2">
                    <xf numFmtId="0" fontId="0" fillId="0" borderId="0" xfId="0"/>
                    <xf numFmtId="0" fontId="1" fillId="0" borderId="0" xfId="0" applyFont="1"/>
                  </cellXfs>
                </styleSheet>
                """);

            for (var index = 0; index < sheets.Count; index++)
                Write(archive, $"xl/worksheets/sheet{index + 1}.xml", Worksheet(sheets[index].Rows));
        }

        return stream.ToArray();
    }

    private static string ContentTypes(int sheetCount)
    {
        var builder = new StringBuilder();
        builder.Append("""
            <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
            <Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types">
              <Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/>
              <Default Extension="xml" ContentType="application/xml"/>
              <Override PartName="/xl/workbook.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/>
              <Override PartName="/xl/styles.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml"/>
            """);
        for (var index = 1; index <= sheetCount; index++)
        {
            builder.Append($"""
              <Override PartName="/xl/worksheets/sheet{index}.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/>
            """);
        }

        builder.Append("</Types>");
        return builder.ToString();
    }

    private static string Workbook(IReadOnlyList<(string Name, IReadOnlyList<string[]> Rows)> sheets)
    {
        var builder = new StringBuilder();
        builder.Append("""
            <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
            <workbook xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships">
              <sheets>
            """);
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var index = 0; index < sheets.Count; index++)
        {
            var name = UniqueSheetName(sheets[index].Name, used);
            builder.Append($"""<sheet name="{Xml(name)}" sheetId="{index + 1}" r:id="rId{index + 1}"/>""");
        }

        builder.Append("</sheets></workbook>");
        return builder.ToString();
    }

    private static string WorkbookRels(int sheetCount)
    {
        var builder = new StringBuilder();
        builder.Append("""
            <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
            <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
            """);
        for (var index = 1; index <= sheetCount; index++)
        {
            builder.Append($"""
              <Relationship Id="rId{index}" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet{index}.xml"/>
            """);
        }

        builder.Append($"""
              <Relationship Id="rId{sheetCount + 1}" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles" Target="styles.xml"/>
            </Relationships>
            """);
        return builder.ToString();
    }

    private static string Worksheet(IReadOnlyList<string[]> rows)
    {
        var columnCount = rows.Count == 0 ? 1 : rows.Max(row => row.Length);
        var widths = new int[columnCount];
        foreach (var row in rows)
        {
            for (var column = 0; column < row.Length; column++)
                widths[column] = Math.Max(widths[column], Math.Min(40, (row[column]?.Length ?? 0) + 2));
        }

        var builder = new StringBuilder();
        builder.Append("""
            <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
            <worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main">
              <cols>
            """);
        for (var column = 0; column < columnCount; column++)
        {
            var width = Math.Max(10, widths[column]);
            builder.Append($"""<col min="{column + 1}" max="{column + 1}" width="{width.ToString(CultureInfo.InvariantCulture)}" customWidth="1"/>""");
        }

        builder.Append("</cols><sheetData>");
        for (var rowIndex = 0; rowIndex < rows.Count; rowIndex++)
        {
            var rowNumber = rowIndex + 1;
            builder.Append($"""<row r="{rowNumber}">""");
            var row = rows[rowIndex];
            for (var column = 0; column < row.Length; column++)
            {
                var reference = ColumnName(column) + rowNumber.ToString(CultureInfo.InvariantCulture);
                var style = rowIndex == 0 ? " s=\"1\"" : string.Empty;
                var text = Xml(row[column] ?? string.Empty);
                var space = text.Length > 0 && (char.IsWhiteSpace(text[0]) || char.IsWhiteSpace(text[^1]))
                    ? " xml:space=\"preserve\""
                    : string.Empty;
                builder.Append($"""<c r="{reference}" t="inlineStr"{style}><is><t{space}>{text}</t></is></c>""");
            }

            builder.Append("</row>");
        }

        builder.Append("</sheetData></worksheet>");
        return builder.ToString();
    }

    private static string UniqueSheetName(string name, HashSet<string> used)
    {
        var cleaned = new string(name.Select(character => ":\\/?*[]".Contains(character) ? ' ' : character).ToArray()).Trim();
        if (cleaned.Length == 0)
            cleaned = "Report";
        if (cleaned.Length > 31)
            cleaned = cleaned[..31];

        var candidate = cleaned;
        var suffix = 2;
        while (!used.Add(candidate))
        {
            var tail = " " + suffix.ToString(CultureInfo.InvariantCulture);
            candidate = (cleaned.Length + tail.Length > 31 ? cleaned[..(31 - tail.Length)] : cleaned) + tail;
            suffix++;
        }

        return candidate;
    }

    private static string ColumnName(int index)
    {
        var name = string.Empty;
        var value = index + 1;
        while (value > 0)
        {
            value--;
            name = (char)('A' + value % 26) + name;
            value /= 26;
        }

        return name;
    }

    private static string Xml(string value)
    {
        var builder = new StringBuilder(value.Length);
        foreach (var character in value)
        {
            if (character < ' ' && character is not '\t' and not '\n' and not '\r')
                continue;

            builder.Append(character switch
            {
                '&' => "&amp;",
                '<' => "&lt;",
                '>' => "&gt;",
                '"' => "&quot;",
                _ => character.ToString()
            });
        }

        return builder.ToString();
    }

    private static void Write(ZipArchive archive, string name, string contents)
    {
        var entry = archive.CreateEntry(name, CompressionLevel.Fastest);
        using var writer = new StreamWriter(entry.Open(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        writer.Write(contents);
    }
}

internal static class PdfFile
{
    public static byte[] Create(string title, IReadOnlyList<(string Name, IReadOnlyList<string[]> Rows)> sheets)
    {
        var widest = sheets.Count == 0 ? 0 : sheets.Max(sheet => sheet.Rows.Count == 0 ? 0 : sheet.Rows.Max(row => row.Length));
        var landscape = widest > 6;
        var pageWidth = landscape ? 842f : 595f;
        var pageHeight = landscape ? 595f : 842f;
        var pages = new List<string>();
        var commands = new StringBuilder();
        var y = 0f;
        const float margin = 36f;
        var fontSize = landscape ? 8f : 9f;
        var leading = fontSize + 3f;

        void FinishPage()
        {
            if (commands.Length == 0)
                return;

            pages.Add(commands.ToString());
            commands.Clear();
        }

        void StartPage()
        {
            FinishPage();
            y = pageHeight - margin;
        }

        StartPage();
        foreach (var sheet in sheets)
        {
            if (y < pageHeight - margin - 20)
            {
                y -= 16;
                if (y < margin + 80)
                    StartPage();
            }

            commands.Append("BT /F2 14 Tf ")
                .Append(margin.ToString("0.##", CultureInfo.InvariantCulture))
                .Append(' ')
                .Append(y.ToString("0.##", CultureInfo.InvariantCulture))
                .Append(" Td (")
                .Append(PdfText(sheet.Name))
                .Append(") Tj ET\n");
            y -= 22;

            if (sheet.Rows.Count == 0)
            {
                commands.Append("BT /F1 10 Tf ")
                    .Append(margin.ToString("0.##", CultureInfo.InvariantCulture))
                    .Append(' ')
                    .Append(y.ToString("0.##", CultureInfo.InvariantCulture))
                    .Append(" Td (No records.) Tj ET\n");
                y -= 18;
                continue;
            }

            var columns = sheet.Rows.Max(row => row.Length);
            var width = (pageWidth - margin * 2) / Math.Max(1, columns);
            var maxChars = Math.Max(4, (int)(width / (fontSize * 0.48f)));

            void DrawRow(string[] row, bool header)
            {
                var wrapped = new List<string>[columns];
                var lineCount = 1;
                for (var column = 0; column < columns; column++)
                {
                    var lines = Wrap(column < row.Length ? row[column] : string.Empty, maxChars);
                    wrapped[column] = lines;
                    lineCount = Math.Max(lineCount, lines.Count);
                }

                var rowHeight = lineCount * leading + 6;
                if (y - rowHeight < margin)
                {
                    StartPage();
                    if (!header)
                        DrawRow(sheet.Rows[0], header: true);
                }

                if (header)
                {
                    commands.Append("0.90 0.95 0.91 rg ")
                        .Append(margin.ToString("0.##", CultureInfo.InvariantCulture))
                        .Append(' ')
                        .Append((y - rowHeight + 4).ToString("0.##", CultureInfo.InvariantCulture))
                        .Append(' ')
                        .Append((pageWidth - margin * 2).ToString("0.##", CultureInfo.InvariantCulture))
                        .Append(' ')
                        .Append(rowHeight.ToString("0.##", CultureInfo.InvariantCulture))
                        .Append(" re f 0 0 0 rg\n");
                }

                for (var column = 0; column < columns; column++)
                {
                    var lines = wrapped[column];
                    for (var line = 0; line < lines.Count; line++)
                    {
                        var textY = y - 4 - fontSize - line * leading;
                        commands.Append("BT ")
                            .Append(header ? "/F2 " : "/F1 ")
                            .Append(fontSize.ToString("0.##", CultureInfo.InvariantCulture))
                            .Append(" Tf ")
                            .Append((margin + column * width + 2).ToString("0.##", CultureInfo.InvariantCulture))
                            .Append(' ')
                            .Append(textY.ToString("0.##", CultureInfo.InvariantCulture))
                            .Append(" Td (")
                            .Append(PdfText(lines[line]))
                            .Append(") Tj ET\n");
                    }
                }

                y -= rowHeight;
            }

            DrawRow(sheet.Rows[0], header: true);
            for (var rowIndex = 1; rowIndex < sheet.Rows.Count; rowIndex++)
                DrawRow(sheet.Rows[rowIndex], header: false);
        }

        commands.Append("BT /F1 8 Tf ")
            .Append(margin.ToString("0.##", CultureInfo.InvariantCulture))
            .Append(' ')
            .Append((margin - 16).ToString("0.##", CultureInfo.InvariantCulture))
            .Append(" Td (")
            .Append(PdfText(title + "  " + DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) + " UTC"))
            .Append(") Tj ET\n");
        FinishPage();

        if (pages.Count == 0)
            pages.Add(string.Empty);

        return Document(pages, pageWidth, pageHeight);
    }

    private static List<string> Wrap(string value, int maxChars)
    {
        var text = value.Replace("\r", " ").Replace("\n", " ").Trim();
        if (text.Length == 0)
            return [string.Empty];

        var lines = new List<string>();
        var remaining = text;
        while (remaining.Length > maxChars && lines.Count < 5)
        {
            var breakAt = remaining.LastIndexOf(' ', Math.Min(maxChars, remaining.Length - 1));
            if (breakAt < 8)
                breakAt = maxChars;

            lines.Add(remaining[..breakAt].TrimEnd());
            remaining = remaining[breakAt..].TrimStart();
        }

        if (lines.Count == 5 && remaining.Length > 0)
            lines[^1] = lines[^1].Length > 3 ? lines[^1][..^3] + "..." : "...";
        else if (remaining.Length > 0)
            lines.Add(remaining);

        return lines;
    }

    private static byte[] Document(IReadOnlyList<string> pages, float pageWidth, float pageHeight)
    {
        var latin1 = Encoding.Latin1;
        var objects = new List<byte[]>
        {
            latin1.GetBytes("<< /Type /Catalog /Pages 2 0 R >>"),
            Array.Empty<byte>(),
            latin1.GetBytes("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>"),
            latin1.GetBytes("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica-Bold /Encoding /WinAnsiEncoding >>")
        };

        var kids = new StringBuilder();
        for (var index = 0; index < pages.Count; index++)
        {
            var content = latin1.GetBytes(pages[index]);
            var contentObject = new byte[content.Length + 64];
            var header = latin1.GetBytes($"<< /Length {content.Length} >>\nstream\n");
            var footer = latin1.GetBytes("\nendstream");
            contentObject = new byte[header.Length + content.Length + footer.Length];
            Buffer.BlockCopy(header, 0, contentObject, 0, header.Length);
            Buffer.BlockCopy(content, 0, contentObject, header.Length, content.Length);
            Buffer.BlockCopy(footer, 0, contentObject, header.Length + content.Length, footer.Length);
            objects.Add(contentObject);

            var contentId = objects.Count;
            var page = latin1.GetBytes(
                $"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {pageWidth.ToString("0.##", CultureInfo.InvariantCulture)} {pageHeight.ToString("0.##", CultureInfo.InvariantCulture)}] /Contents {contentId} 0 R /Resources << /Font << /F1 3 0 R /F2 4 0 R >> >> >>");
            objects.Add(page);
            var pageId = objects.Count;
            if (kids.Length > 0)
                kids.Append(' ');
            kids.Append(pageId).Append(" 0 R");
        }

        objects[1] = latin1.GetBytes($"<< /Type /Pages /Count {pages.Count} /Kids [{kids}] >>");

        using var output = new MemoryStream();
        void WriteAscii(string text) => output.Write(Encoding.ASCII.GetBytes(text));

        WriteAscii("%PDF-1.4\n");
        var offsets = new long[objects.Count + 1];
        for (var index = 0; index < objects.Count; index++)
        {
            offsets[index + 1] = output.Position;
            WriteAscii($"{index + 1} 0 obj\n");
            output.Write(objects[index]);
            WriteAscii("\nendobj\n");
        }

        var xref = output.Position;
        WriteAscii($"xref\n0 {objects.Count + 1}\n");
        WriteAscii("0000000000 65535 f \n");
        for (var index = 1; index <= objects.Count; index++)
            WriteAscii(offsets[index].ToString("0000000000", CultureInfo.InvariantCulture) + " 00000 n \n");

        WriteAscii($"trailer << /Size {objects.Count + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF");
        return output.ToArray();
    }

    private static string PdfText(string value)
    {
        var builder = new StringBuilder(value.Length);
        foreach (var character in value)
        {
            var current = character > 255 ? '?' : character;
            if (current < 32)
                current = ' ';
            if (current is '\\' or '(' or ')')
                builder.Append('\\');
            builder.Append(current);
        }

        return builder.ToString();
    }
}
