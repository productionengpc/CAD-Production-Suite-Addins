using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Xml.Linq;

namespace InventorProductionSuite.Core;

/// <summary>
/// Zero-dependency native Excel (.xlsx) workbook writer built purely on System.IO.Compression + System.Xml.Linq.
/// Supports multiple sheets, styled dark-navy headers, zebra row striping, bold totals, numeric formatting,
/// auto-calculated column widths, frozen top row, and auto-filters.
/// </summary>
public sealed class SimpleXlsxWorkbook
{
    private readonly List<SimpleXlsxSheet> _sheets = new();

    public SimpleXlsxSheet AddSheet(string name)
    {
        string safe = SanitizeSheetName(name);
        int suffix = 1;
        string candidate = safe;
        while (_sheets.Any(s => string.Equals(s.Name, candidate, StringComparison.OrdinalIgnoreCase)))
        {
            string tag = $"_{++suffix}";
            candidate = safe.Length + tag.Length > 31
                ? safe[..(31 - tag.Length)] + tag
                : safe + tag;
        }
        var sheet = new SimpleXlsxSheet(candidate);
        _sheets.Add(sheet);
        return sheet;
    }

    public void Save(string filePath)
    {
        if (_sheets.Count == 0)
        {
            AddSheet("Sheet1");
        }

        string? dir = Path.GetDirectoryName(filePath);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        if (File.Exists(filePath))
        {
            File.Delete(filePath);
        }

        using var zip = ZipFile.Open(filePath, ZipArchiveMode.Create);

        WriteXml(zip, "[Content_Types].xml", BuildContentTypesXml());
        WriteXml(zip, "_rels/.rels", BuildRootRelsXml());
        WriteXml(zip, "xl/workbook.xml", BuildWorkbookXml());
        WriteXml(zip, "xl/_rels/workbook.xml.rels", BuildWorkbookRelsXml());
        WriteXml(zip, "xl/styles.xml", BuildStylesXml());

        for (int i = 0; i < _sheets.Count; i++)
        {
            WriteXml(zip, $"xl/worksheets/sheet{i + 1}.xml", BuildWorksheetXml(_sheets[i]));
        }
    }

    private static string SanitizeSheetName(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "Sheet";
        var sb = new StringBuilder(name.Length);
        foreach (char c in name)
        {
            if (c is '\\' or '/' or '?' or '*' or '[' or ']' or ':')
                sb.Append('_');
            else
                sb.Append(c);
        }
        string cleaned = sb.ToString().Trim().Trim('\'');
        if (cleaned.Length == 0) cleaned = "Sheet";
        return cleaned.Length > 31 ? cleaned[..31] : cleaned;
    }

    private static void WriteXml(ZipArchive zip, string entryPath, XDocument doc)
    {
        ZipArchiveEntry entry = zip.CreateEntry(entryPath, CompressionLevel.Optimal);
        using Stream stream = entry.Open();
        using var writer = new StreamWriter(stream, new UTF8Encoding(false));
        doc.Save(writer, SaveOptions.DisableFormatting);
    }

    private XDocument BuildContentTypesXml()
    {
        XNamespace ns = "http://schemas.openxmlformats.org/package/2006/content-types";
        var root = new XElement(ns + "Types",
            new XElement(ns + "Default", new XAttribute("Extension", "rels"), new XAttribute("ContentType", "application/vnd.openxmlformats-package.relationships+xml")),
            new XElement(ns + "Default", new XAttribute("Extension", "xml"), new XAttribute("ContentType", "application/xml")),
            new XElement(ns + "Override", new XAttribute("PartName", "/xl/workbook.xml"), new XAttribute("ContentType", "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml")),
            new XElement(ns + "Override", new XAttribute("PartName", "/xl/styles.xml"), new XAttribute("ContentType", "application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml")));

        for (int i = 0; i < _sheets.Count; i++)
        {
            root.Add(new XElement(ns + "Override",
                new XAttribute("PartName", $"/xl/worksheets/sheet{i + 1}.xml"),
                new XAttribute("ContentType", "application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml")));
        }

        return new XDocument(new XDeclaration("1.0", "UTF-8", "yes"), root);
    }

    private static XDocument BuildRootRelsXml()
    {
        XNamespace ns = "http://schemas.openxmlformats.org/package/2006/relationships";
        return new XDocument(
            new XDeclaration("1.0", "UTF-8", "yes"),
            new XElement(ns + "Relationships",
                new XElement(ns + "Relationship",
                    new XAttribute("Id", "rId1"),
                    new XAttribute("Type", "http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument"),
                    new XAttribute("Target", "xl/workbook.xml"))));
    }

    private XDocument BuildWorkbookXml()
    {
        XNamespace ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        XNamespace rNs = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";

        var sheetsEl = new XElement(ns + "sheets");
        for (int i = 0; i < _sheets.Count; i++)
        {
            sheetsEl.Add(new XElement(ns + "sheet",
                new XAttribute("name", _sheets[i].Name),
                new XAttribute("sheetId", i + 1),
                new XAttribute(rNs + "id", $"rId{i + 1}")));
        }

        return new XDocument(
            new XDeclaration("1.0", "UTF-8", "yes"),
            new XElement(ns + "workbook",
                new XAttribute(XNamespace.Xmlns + "r", rNs),
                sheetsEl));
    }

    private XDocument BuildWorkbookRelsXml()
    {
        XNamespace ns = "http://schemas.openxmlformats.org/package/2006/relationships";
        var rels = new XElement(ns + "Relationships");
        for (int i = 0; i < _sheets.Count; i++)
        {
            rels.Add(new XElement(ns + "Relationship",
                new XAttribute("Id", $"rId{i + 1}"),
                new XAttribute("Type", "http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet"),
                new XAttribute("Target", $"worksheets/sheet{i + 1}.xml")));
        }

        rels.Add(new XElement(ns + "Relationship",
            new XAttribute("Id", $"rId{_sheets.Count + 1}"),
            new XAttribute("Type", "http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles"),
            new XAttribute("Target", "styles.xml")));

        return new XDocument(new XDeclaration("1.0", "UTF-8", "yes"), rels);
    }

    /// <summary>
    /// Style indices:
    /// 0 = Default text
    /// 1 = Header (Dark Navy bg, White Bold text)
    /// 2 = Zebra row text (Light gray-blue tint)
    /// 3 = Numeric 2dp (normal)
    /// 4 = Numeric 2dp (zebra)
    /// 5 = Bold Totals row text (Soft blue-gray bg)
    /// 6 = Bold Totals row numeric 2dp
    /// 7 = Error / Alert cell (Light red bg, dark red bold)
    /// 8 = Warning cell (Light amber bg, dark amber bold)
    /// 9 = OK / Pass cell (Light green bg, dark green bold)
    /// </summary>
    private static XDocument BuildStylesXml()
    {
        XNamespace ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        return new XDocument(
            new XDeclaration("1.0", "UTF-8", "yes"),
            new XElement(ns + "styleSheet",
                new XElement(ns + "numFmts", new XAttribute("count", 1),
                    new XElement(ns + "numFmt", new XAttribute("numFmtId", 164), new XAttribute("formatCode", "#,##0.00"))),
                new XElement(ns + "fonts", new XAttribute("count", 6),
                    // 0: Normal
                    new XElement(ns + "font",
                        new XElement(ns + "sz", new XAttribute("val", 10)),
                        new XElement(ns + "name", new XAttribute("val", "Barlow"))),
                    // 1: Header White Bold
                    new XElement(ns + "font",
                        new XElement(ns + "b"),
                        new XElement(ns + "sz", new XAttribute("val", 10)),
                        new XElement(ns + "color", new XAttribute("rgb", "FFFFFFFF")),
                        new XElement(ns + "name", new XAttribute("val", "Barlow"))),
                    // 2: Bold Dark
                    new XElement(ns + "font",
                        new XElement(ns + "b"),
                        new XElement(ns + "sz", new XAttribute("val", 10)),
                        new XElement(ns + "color", new XAttribute("rgb", "FF102A43")),
                        new XElement(ns + "name", new XAttribute("val", "Barlow"))),
                    // 3: Error Red Bold
                    new XElement(ns + "font",
                        new XElement(ns + "b"),
                        new XElement(ns + "sz", new XAttribute("val", 10)),
                        new XElement(ns + "color", new XAttribute("rgb", "FF9B1C1C")),
                        new XElement(ns + "name", new XAttribute("val", "Barlow"))),
                    // 4: Warning Amber Bold
                    new XElement(ns + "font",
                        new XElement(ns + "b"),
                        new XElement(ns + "sz", new XAttribute("val", 10)),
                        new XElement(ns + "color", new XAttribute("rgb", "FF92400E")),
                        new XElement(ns + "name", new XAttribute("val", "Barlow"))),
                    // 5: OK Green Bold
                    new XElement(ns + "font",
                        new XElement(ns + "b"),
                        new XElement(ns + "sz", new XAttribute("val", 10)),
                        new XElement(ns + "color", new XAttribute("rgb", "FF166534")),
                        new XElement(ns + "name", new XAttribute("val", "Barlow")))
                ),
                new XElement(ns + "fills", new XAttribute("count", 8),
                    new XElement(ns + "fill", new XElement(ns + "patternFill", new XAttribute("patternType", "none"))),
                    new XElement(ns + "fill", new XElement(ns + "patternFill", new XAttribute("patternType", "gray125"))),
                    // 2: Header Navy
                    new XElement(ns + "fill", new XElement(ns + "patternFill", new XAttribute("patternType", "solid"),
                        new XElement(ns + "fgColor", new XAttribute("rgb", "FF1B365D")))),
                    // 3: Zebra Light Tint
                    new XElement(ns + "fill", new XElement(ns + "patternFill", new XAttribute("patternType", "solid"),
                        new XElement(ns + "fgColor", new XAttribute("rgb", "FFF4F7FA")))),
                    // 4: Totals Blue-Gray
                    new XElement(ns + "fill", new XElement(ns + "patternFill", new XAttribute("patternType", "solid"),
                        new XElement(ns + "fgColor", new XAttribute("rgb", "FFE2E8F0")))),
                    // 5: Error Pink
                    new XElement(ns + "fill", new XElement(ns + "patternFill", new XAttribute("patternType", "solid"),
                        new XElement(ns + "fgColor", new XAttribute("rgb", "FFFDE8E8")))),
                    // 6: Warning Amber
                    new XElement(ns + "fill", new XElement(ns + "patternFill", new XAttribute("patternType", "solid"),
                        new XElement(ns + "fgColor", new XAttribute("rgb", "FFFEF3C7")))),
                    // 7: OK Green
                    new XElement(ns + "fill", new XElement(ns + "patternFill", new XAttribute("patternType", "solid"),
                        new XElement(ns + "fgColor", new XAttribute("rgb", "FFDCFCE7"))))
                ),
                new XElement(ns + "borders", new XAttribute("count", 2),
                    new XElement(ns + "border",
                        new XElement(ns + "left"), new XElement(ns + "right"), new XElement(ns + "top"), new XElement(ns + "bottom"), new XElement(ns + "diagonal")),
                    new XElement(ns + "border",
                        new XElement(ns + "left", new XAttribute("style", "thin"), new XElement(ns + "color", new XAttribute("rgb", "FFD9E2EC"))),
                        new XElement(ns + "right", new XAttribute("style", "thin"), new XElement(ns + "color", new XAttribute("rgb", "FFD9E2EC"))),
                        new XElement(ns + "top", new XAttribute("style", "thin"), new XElement(ns + "color", new XAttribute("rgb", "FFD9E2EC"))),
                        new XElement(ns + "bottom", new XAttribute("style", "thin"), new XElement(ns + "color", new XAttribute("rgb", "FFD9E2EC"))),
                        new XElement(ns + "diagonal"))
                ),
                new XElement(ns + "cellStyleXfs", new XAttribute("count", 1),
                    new XElement(ns + "xf", new XAttribute("numFmtId", 0), new XAttribute("fontId", 0), new XAttribute("fillId", 0), new XAttribute("borderId", 0))),
                new XElement(ns + "cellXfs", new XAttribute("count", 10),
                    // 0: Default
                    new XElement(ns + "xf", new XAttribute("numFmtId", 0), new XAttribute("fontId", 0), new XAttribute("fillId", 0), new XAttribute("borderId", 1), new XAttribute("xfId", 0), new XAttribute("applyBorder", 1)),
                    // 1: Header
                    new XElement(ns + "xf", new XAttribute("numFmtId", 0), new XAttribute("fontId", 1), new XAttribute("fillId", 2), new XAttribute("borderId", 1), new XAttribute("xfId", 0), new XAttribute("applyFont", 1), new XAttribute("applyFill", 1), new XAttribute("applyBorder", 1), new XAttribute("applyAlignment", 1),
                        new XElement(ns + "alignment", new XAttribute("horizontal", "center"), new XAttribute("vertical", "center"), new XAttribute("wrapText", 1))),
                    // 2: Zebra
                    new XElement(ns + "xf", new XAttribute("numFmtId", 0), new XAttribute("fontId", 0), new XAttribute("fillId", 3), new XAttribute("borderId", 1), new XAttribute("xfId", 0), new XAttribute("applyFill", 1), new XAttribute("applyBorder", 1)),
                    // 3: Numeric 2dp normal
                    new XElement(ns + "xf", new XAttribute("numFmtId", 164), new XAttribute("fontId", 0), new XAttribute("fillId", 0), new XAttribute("borderId", 1), new XAttribute("xfId", 0), new XAttribute("applyNumberFormat", 1), new XAttribute("applyBorder", 1)),
                    // 4: Numeric 2dp zebra
                    new XElement(ns + "xf", new XAttribute("numFmtId", 164), new XAttribute("fontId", 0), new XAttribute("fillId", 3), new XAttribute("borderId", 1), new XAttribute("xfId", 0), new XAttribute("applyNumberFormat", 1), new XAttribute("applyFill", 1), new XAttribute("applyBorder", 1)),
                    // 5: Totals text
                    new XElement(ns + "xf", new XAttribute("numFmtId", 0), new XAttribute("fontId", 2), new XAttribute("fillId", 4), new XAttribute("borderId", 1), new XAttribute("xfId", 0), new XAttribute("applyFont", 1), new XAttribute("applyFill", 1), new XAttribute("applyBorder", 1)),
                    // 6: Totals numeric
                    new XElement(ns + "xf", new XAttribute("numFmtId", 164), new XAttribute("fontId", 2), new XAttribute("fillId", 4), new XAttribute("borderId", 1), new XAttribute("xfId", 0), new XAttribute("applyNumberFormat", 1), new XAttribute("applyFont", 1), new XAttribute("applyFill", 1), new XAttribute("applyBorder", 1)),
                    // 7: Error
                    new XElement(ns + "xf", new XAttribute("numFmtId", 0), new XAttribute("fontId", 3), new XAttribute("fillId", 5), new XAttribute("borderId", 1), new XAttribute("xfId", 0), new XAttribute("applyFont", 1), new XAttribute("applyFill", 1), new XAttribute("applyBorder", 1)),
                    // 8: Warning
                    new XElement(ns + "xf", new XAttribute("numFmtId", 0), new XAttribute("fontId", 4), new XAttribute("fillId", 6), new XAttribute("borderId", 1), new XAttribute("xfId", 0), new XAttribute("applyFont", 1), new XAttribute("applyFill", 1), new XAttribute("applyBorder", 1)),
                    // 9: OK
                    new XElement(ns + "xf", new XAttribute("numFmtId", 0), new XAttribute("fontId", 5), new XAttribute("fillId", 7), new XAttribute("borderId", 1), new XAttribute("xfId", 0), new XAttribute("applyFont", 1), new XAttribute("applyFill", 1), new XAttribute("applyBorder", 1))
                )));
    }

    private static XDocument BuildWorksheetXml(SimpleXlsxSheet sheet)
    {
        XNamespace ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

        int maxCols = Math.Max(sheet.Headers.Count, sheet.Rows.Count > 0 ? sheet.Rows.Max(r => r.Values.Length) : 1);
        double[] colWidths = new double[maxCols];
        for (int c = 0; c < maxCols; c++) colWidths[c] = 10;

        for (int c = 0; c < sheet.Headers.Count; c++)
        {
            colWidths[c] = Math.Max(colWidths[c], Math.Min(42, sheet.Headers[c].Length + 4));
        }
        foreach (SimpleXlsxRow row in sheet.Rows)
        {
            for (int c = 0; c < row.Values.Length && c < maxCols; c++)
            {
                string s = FormatForWidth(row.Values[c]);
                colWidths[c] = Math.Max(colWidths[c], Math.Min(48, s.Length + 3));
            }
        }

        var colsEl = new XElement(ns + "cols");
        for (int c = 0; c < maxCols; c++)
        {
            colsEl.Add(new XElement(ns + "col",
                new XAttribute("min", c + 1),
                new XAttribute("max", c + 1),
                new XAttribute("width", colWidths[c].ToString("0.0", CultureInfo.InvariantCulture)),
                new XAttribute("customWidth", 1)));
        }

        var sheetData = new XElement(ns + "sheetData");
        int rowIndex = 1;

        if (sheet.Headers.Count > 0)
        {
            var headerRow = new XElement(ns + "row", new XAttribute("r", rowIndex), new XAttribute("ht", 24), new XAttribute("customHeight", 1));
            for (int c = 0; c < sheet.Headers.Count; c++)
            {
                headerRow.Add(BuildCell(ns, c, rowIndex, sheet.Headers[c], styleIdx: 1));
            }
            sheetData.Add(headerRow);
            rowIndex++;
        }

        for (int r = 0; r < sheet.Rows.Count; r++)
        {
            SimpleXlsxRow row = sheet.Rows[r];
            bool zebra = (r % 2) == 1;
            var rowEl = new XElement(ns + "row", new XAttribute("r", rowIndex));

            for (int c = 0; c < row.Values.Length; c++)
            {
                object? val = row.Values[c];
                bool isDecimal = val is double or float or decimal;
                int style = row.Kind switch
                {
                    XlsxRowKind.Total => isDecimal ? 6 : 5,
                    XlsxRowKind.Error => 7,
                    XlsxRowKind.Warning => 8,
                    XlsxRowKind.Success => 9,
                    _ => isDecimal ? (zebra ? 4 : 3) : (zebra ? 2 : 0)
                };

                rowEl.Add(BuildCell(ns, c, rowIndex, val, style));
            }

            sheetData.Add(rowEl);
            rowIndex++;
        }

        var sheetViews = new XElement(ns + "sheetViews",
            new XElement(ns + "sheetView",
                new XAttribute("workbookViewId", 0),
                sheet.Headers.Count > 0
                    ? new XElement(ns + "pane",
                        new XAttribute("ySplit", 1),
                        new XAttribute("topLeftCell", "A2"),
                        new XAttribute("activePane", "bottomLeft"),
                        new XAttribute("state", "frozen"))
                    : null));

        var worksheet = new XElement(ns + "worksheet",
            sheetViews,
            colsEl,
            sheetData);

        if (sheet.Headers.Count > 0 && rowIndex > 2)
        {
            string endRef = $"{GetColLetter(maxCols - 1)}{rowIndex - 1}";
            worksheet.Add(new XElement(ns + "autoFilter", new XAttribute("ref", $"A1:{endRef}")));
        }

        return new XDocument(new XDeclaration("1.0", "UTF-8", "yes"), worksheet);
    }

    private static XElement BuildCell(XNamespace ns, int colZeroBased, int rowOneBased, object? value, int styleIdx)
    {
        string cellRef = $"{GetColLetter(colZeroBased)}{rowOneBased}";
        if (value is null)
        {
            return new XElement(ns + "c", new XAttribute("r", cellRef), new XAttribute("s", styleIdx));
        }

        if (value is int i)
        {
            return new XElement(ns + "c",
                new XAttribute("r", cellRef),
                new XAttribute("s", styleIdx),
                new XElement(ns + "v", i.ToString(CultureInfo.InvariantCulture)));
        }

        if (value is long l)
        {
            return new XElement(ns + "c",
                new XAttribute("r", cellRef),
                new XAttribute("s", styleIdx),
                new XElement(ns + "v", l.ToString(CultureInfo.InvariantCulture)));
        }

        if (value is double d && !double.IsNaN(d) && !double.IsInfinity(d))
        {
            return new XElement(ns + "c",
                new XAttribute("r", cellRef),
                new XAttribute("s", styleIdx),
                new XElement(ns + "v", d.ToString("0.####", CultureInfo.InvariantCulture)));
        }

        if (value is decimal dec)
        {
            return new XElement(ns + "c",
                new XAttribute("r", cellRef),
                new XAttribute("s", styleIdx),
                new XElement(ns + "v", dec.ToString("0.####", CultureInfo.InvariantCulture)));
        }

        string text = SanitizeXmlString(value.ToString() ?? "");
        return new XElement(ns + "c",
            new XAttribute("r", cellRef),
            new XAttribute("t", "inlineStr"),
            new XAttribute("s", styleIdx),
            new XElement(ns + "is", new XElement(ns + "t", text)));
    }

    private static string FormatForWidth(object? val)
    {
        return val switch
        {
            null => "",
            double d => d.ToString("#,##0.00", CultureInfo.InvariantCulture),
            decimal dec => dec.ToString("#,##0.00", CultureInfo.InvariantCulture),
            _ => val.ToString() ?? ""
        };
    }

    private static string SanitizeXmlString(string input)
    {
        var sb = new StringBuilder(input.Length);
        foreach (char ch in input)
        {
            if (ch == '\t' || ch == '\n' || ch == '\r' || (ch >= 0x20 && ch <= 0xD7FF) || (ch >= 0xE000 && ch <= 0xFFFD))
            {
                sb.Append(ch);
            }
        }
        return sb.ToString();
    }

    public static string GetColLetter(int colZeroBased)
    {
        int n = colZeroBased + 1;
        string result = "";
        while (n > 0)
        {
            int rem = (n - 1) % 26;
            result = (char)('A' + rem) + result;
            n = (n - 1) / 26;
        }
        return result;
    }
}

public enum XlsxRowKind
{
    Normal,
    Total,
    Error,
    Warning,
    Success
}

public sealed class SimpleXlsxRow
{
    public object?[] Values { get; }
    public XlsxRowKind Kind { get; }

    public SimpleXlsxRow(object?[] values, XlsxRowKind kind = XlsxRowKind.Normal)
    {
        Values = values;
        Kind = kind;
    }
}

public sealed class SimpleXlsxSheet
{
    public string Name { get; }
    public List<string> Headers { get; } = new();
    public List<SimpleXlsxRow> Rows { get; } = new();

    public SimpleXlsxSheet(string name) => Name = name;

    public void SetHeaders(params string[] headers)
    {
        Headers.Clear();
        Headers.AddRange(headers);
    }

    public void AddRow(params object?[] values) => Rows.Add(new SimpleXlsxRow(values, XlsxRowKind.Normal));
    public void AddTotalRow(params object?[] values) => Rows.Add(new SimpleXlsxRow(values, XlsxRowKind.Total));
    public void AddStyledRow(XlsxRowKind kind, params object?[] values) => Rows.Add(new SimpleXlsxRow(values, kind));
}
