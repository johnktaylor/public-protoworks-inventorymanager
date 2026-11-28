using System.Globalization;
using System.Text;
using InventoryManager.Core.Reports;
using InventoryManager.Data.Infrastructure;
using SkiaSharp;

namespace InventoryManager.Services;

/// <summary>
/// Renders a report as an A4 portrait PDF with SkiaSharp. Long cells wrap to
/// their column width, a row never splits across pages, and the file is written
/// to a temporary name before it is moved into place.
/// </summary>
public sealed class SkiaReportPdfExporter : IReportPdfExporter
{
    private const float PageWidth = 595f;
    private const float PageHeight = 842f;
    private const float Margin = 40f;
    private const float FooterSpace = 20f;
    private const float CellPadding = 4f;
    private const float RowPadding = 3f;
    private const float LineHeight = 11f;
    private const float HeaderHeight = 20f;
    private const float MetaLineHeight = 14f;

    /// <summary>
    /// Cap on wrapped scope and generated-at lines. A pathological path (up to
    /// 1,000 segments) must not push the table off the first page.
    /// </summary>
    private const int MaxHeaderMetaLines = 3;

    private const string Ellipsis = "…";

    private static readonly SKColor TextColor = new(0x1A, 0x1A, 0x1A);
    private static readonly SKColor MutedColor = new(0x5A, 0x5A, 0x5A);
    private static readonly SKColor OverdueColor = new(0xC6, 0x28, 0x28);
    private static readonly SKColor ZebraColor = new(0xF2, 0xF2, 0xF2);
    private static readonly SKColor RuleColor = new(0xB0, 0xB0, 0xB0);

    public async Task ExportAsync(
        InventoryReport report,
        string destinationPath,
        string? activeDatabasePath,
        IReadOnlyList<string> knownDatabasePaths,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(report);
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationPath);

        string fullPath = Path.GetFullPath(destinationPath);

        TransferDestinationGuard.EnsureSafeExportDestination(
            fullPath,
            activeDatabasePath,
            knownDatabasePaths);

        string? directory = Path.GetDirectoryName(fullPath);

        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        string temporaryPath = $"{fullPath}.tmp-{Guid.NewGuid():N}";

        try
        {
            await Task.Run(
                () => WriteDocument(report, temporaryPath, cancellationToken),
                cancellationToken);

            cancellationToken.ThrowIfCancellationRequested();

            // Re-check immediately before the move: the destination is user
            // supplied and may have been replaced while the PDF was rendering.
            TransferDestinationGuard.EnsureSafeExportDestination(
                fullPath,
                activeDatabasePath,
                knownDatabasePaths);

            File.Move(temporaryPath, fullPath, overwrite: true);
        }
        catch
        {
            TryDelete(temporaryPath);
            throw;
        }
    }

    private static void WriteDocument(
        InventoryReport report,
        string destinationPath,
        CancellationToken cancellationToken)
    {
        FileStreamOptions streamOptions = new()
        {
            Mode = FileMode.CreateNew,
            Access = FileAccess.Write,
            Share = FileShare.None,
        };

        if (!OperatingSystem.IsWindows())
        {
            // Create the file with its final mode atomically instead of widening
            // then narrowing the permissions after creation.
            streamOptions.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        }

        using FileStream stream = new(destinationPath, streamOptions);

        using SKDocument document = SKDocument.CreatePdf(stream);
        using ReportFonts fonts = new();
        TextRenderer text = new(SKFontManager.Default);

        using SKPaint titlePaint = CreateTextPaint(fonts.Bold, 18f, TextColor);
        using SKPaint metaPaint = CreateTextPaint(fonts.Body, 9f, MutedColor);
        using SKPaint headerPaint = CreateTextPaint(fonts.Bold, 8.5f, TextColor);
        using SKPaint rowPaint = CreateTextPaint(fonts.Body, 8.5f, TextColor);
        using SKPaint overduePaint = CreateTextPaint(fonts.Body, 8.5f, OverdueColor);
        using SKPaint footerPaint = CreateTextPaint(fonts.Body, 8f, MutedColor);
        using SKPaint zebraPaint = new() { Color = ZebraColor, Style = SKPaintStyle.Fill };
        using SKPaint rulePaint = new()
        {
            Color = RuleColor,
            Style = SKPaintStyle.Stroke,
            StrokeWidth = 0.6f,
        };

        float contentWidth = PageWidth - (Margin * 2f);
        float contentBottom = PageHeight - Margin - FooterSpace;
        float totalWeight = (float)report.Columns.Sum(column => column.Width);

        float[] widths = report.Columns
            .Select(column => totalWeight > 0
                ? (float)(contentWidth * (column.Width / totalWeight))
                : 0f)
            .ToArray();

        // A row is capped to what fits on a fresh page, so an unusually long
        // cell is truncated with an ellipsis instead of spilling past the edge.
        int maxLinesPerRow = Math.Max(
            1,
            (int)Math.Floor(
                (contentBottom - (Margin + HeaderHeight) - (RowPadding * 2f)) / LineHeight));

        int pageNumber = 1;
        SKCanvas canvas = document.BeginPage(PageWidth, PageHeight);

        cancellationToken.ThrowIfCancellationRequested();

        float y = DrawReportHeader(canvas, report, contentWidth, titlePaint, metaPaint, text);

        if (report.Rows.Count == 0 || report.Columns.Count == 0)
        {
            text.Draw(canvas, "No items match this report.", Margin, y + 10f, rowPaint);
            DrawFooter(canvas, pageNumber, footerPaint, text);
            document.EndPage();
            document.Close();
            return;
        }

        y = DrawTableHeader(canvas, report, widths, y, headerPaint, rulePaint, text);

        for (int rowIndex = 0; rowIndex < report.Rows.Count; rowIndex++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            ReportRow row = report.Rows[rowIndex];

            List<string>[] cellLines = WrapRow(
                row,
                report,
                widths,
                rowPaint,
                maxLinesPerRow,
                text);

            float rowHeight = RowPadding * 2f;

            foreach (List<string> lines in cellLines)
            {
                rowHeight = Math.Max(
                    rowHeight,
                    (lines.Count * LineHeight) + (RowPadding * 2f));
            }

            if (y + rowHeight > contentBottom)
            {
                // Start a new page. On the first page this also moves a row the
                // report header left too little room for. The cap above
                // guarantees the row fits once it is alone beneath a table
                // header.
                DrawFooter(canvas, pageNumber, footerPaint, text);
                document.EndPage();

                pageNumber++;
                canvas = document.BeginPage(PageWidth, PageHeight);
                y = DrawTableHeader(canvas, report, widths, Margin, headerPaint, rulePaint, text);
            }

            if (rowIndex % 2 == 1)
            {
                canvas.DrawRect(
                    new SKRect(Margin, y, PageWidth - Margin, y + rowHeight),
                    zebraPaint);
            }

            SKPaint paint = row.Emphasis == ReportRowEmphasis.Overdue
                ? overduePaint
                : rowPaint;

            DrawRow(canvas, report, row, cellLines, widths, y, paint, text);

            y += rowHeight;
        }

        DrawFooter(canvas, pageNumber, footerPaint, text);
        document.EndPage();
        document.Close();
    }

    private static float DrawReportHeader(
        SKCanvas canvas,
        InventoryReport report,
        float contentWidth,
        SKPaint titlePaint,
        SKPaint metaPaint,
        TextRenderer text)
    {
        float y = Margin + 18f;

        text.Draw(canvas, report.Title, Margin, y, titlePaint);
        y += 20f;

        foreach (string line in WrapText(report.Scope, contentWidth, metaPaint, text, MaxHeaderMetaLines))
        {
            text.Draw(canvas, line, Margin, y, metaPaint);
            y += MetaLineHeight;
        }

        string generated = $"Generated {report.GeneratedAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)}";

        foreach (string line in WrapText(generated, contentWidth, metaPaint, text, MaxHeaderMetaLines))
        {
            text.Draw(canvas, line, Margin, y, metaPaint);
            y += MetaLineHeight;
        }

        // The table starts at the returned y, so a capped header can shrink the
        // space above the table but never overlaps it.
        return y + 8f;
    }

    private static float DrawTableHeader(
        SKCanvas canvas,
        InventoryReport report,
        float[] widths,
        float top,
        SKPaint headerPaint,
        SKPaint rulePaint,
        TextRenderer text)
    {
        float x = Margin;
        float baseline = top + 14f;

        for (int index = 0; index < report.Columns.Count; index++)
        {
            ReportColumn column = report.Columns[index];
            string header = FitHeader(column.Header, widths[index], headerPaint, text);
            float textWidth = text.Measure(header, headerPaint);
            float textX = column.IsNumeric
                ? x + widths[index] - CellPadding - textWidth
                : x + CellPadding;

            text.Draw(canvas, header, textX, baseline, headerPaint);
            x += widths[index];
        }

        float bottom = top + HeaderHeight;
        canvas.DrawLine(Margin, bottom, PageWidth - Margin, bottom, rulePaint);

        return bottom;
    }

    /// <summary>
    /// Keeps a header inside its own column. "Maintenance date" at the header
    /// size is wider than its column, and drawing it untrimmed would print it
    /// over the next one, so an over-long header is ellipsized the way the
    /// on-screen table already trims it.
    /// </summary>
    private static string FitHeader(
        string header,
        float columnWidth,
        SKPaint paint,
        TextRenderer renderer)
    {
        float maxWidth = Math.Max(1f, columnWidth - (CellPadding * 2f));

        return renderer.Measure(header, paint) <= maxWidth
            ? header
            : Ellipsize(header, maxWidth, paint, renderer);
    }

    private static List<string>[] WrapRow(
        ReportRow row,
        InventoryReport report,
        float[] widths,
        SKPaint paint,
        int maxLines,
        TextRenderer text)
    {
        List<string>[] cells = new List<string>[report.Columns.Count];

        for (int index = 0; index < report.Columns.Count; index++)
        {
            string cellText = index < row.Cells.Count ? row.Cells[index] : string.Empty;
            float maxWidth = Math.Max(1f, widths[index] - (CellPadding * 2f));
            cells[index] = WrapText(cellText, maxWidth, paint, text, maxLines);
        }

        return cells;
    }

    private static void DrawRow(
        SKCanvas canvas,
        InventoryReport report,
        ReportRow row,
        List<string>[] cellLines,
        float[] widths,
        float top,
        SKPaint paint,
        TextRenderer text)
    {
        float x = Margin;

        for (int index = 0; index < report.Columns.Count; index++)
        {
            float baseline = top + RowPadding + paint.TextSize;

            foreach (string line in cellLines[index])
            {
                float textWidth = text.Measure(line, paint);
                float textX = report.Columns[index].IsNumeric
                    ? x + widths[index] - CellPadding - textWidth
                    : x + CellPadding;

                text.Draw(canvas, line, textX, baseline, paint);
                baseline += LineHeight;
            }

            x += widths[index];
        }
    }

    private static void DrawFooter(
        SKCanvas canvas,
        int pageNumber,
        SKPaint paint,
        TextRenderer text)
    {
        string footerText = $"Page {pageNumber.ToString(CultureInfo.InvariantCulture)}";
        float width = text.Measure(footerText, paint);

        text.Draw(
            canvas,
            footerText,
            (PageWidth - width) / 2f,
            PageHeight - 18f,
            paint);
    }

    private static List<string> WrapText(
        string text,
        float maxWidth,
        SKPaint paint,
        TextRenderer renderer,
        int maxLines = int.MaxValue)
    {
        List<string> lines = [];

        if (string.IsNullOrWhiteSpace(text))
        {
            lines.Add(string.Empty);
            return lines;
        }

        foreach (string paragraph in text.Split('\n'))
        {
            string[] words = paragraph.Split(' ', StringSplitOptions.RemoveEmptyEntries);

            if (words.Length == 0)
            {
                lines.Add(string.Empty);
                continue;
            }

            StringBuilder line = new();

            foreach (string word in words)
            {
                string candidate = line.Length == 0 ? word : $"{line} {word}";

                if (renderer.Measure(candidate, paint) <= maxWidth)
                {
                    line.Clear();
                    line.Append(candidate);
                    continue;
                }

                if (line.Length > 0)
                {
                    lines.Add(line.ToString());
                    line.Clear();
                }

                string remainder = word;

                while (renderer.Measure(remainder, paint) > maxWidth && remainder.Length > 1)
                {
                    int split = FindFittingPrefixLength(remainder, maxWidth, paint, renderer);
                    lines.Add(remainder[..split]);
                    remainder = remainder[split..];
                }

                line.Append(remainder);
            }

            if (line.Length > 0)
            {
                lines.Add(line.ToString());
            }
        }

        if (lines.Count > maxLines)
        {
            // Truncate rather than draw past the page edge. The last line keeps
            // as much text as fits with an ellipsis.
            lines = lines.Take(maxLines).ToList();
            lines[^1] = Ellipsize(lines[^1], maxWidth, paint, renderer);
        }

        return lines;
    }

    private static int FindFittingPrefixLength(
        string text,
        float maxWidth,
        SKPaint paint,
        TextRenderer renderer)
    {
        int low = 1;
        int high = text.Length;
        int best = 1;

        while (low <= high)
        {
            int middle = (low + high) / 2;

            if (renderer.Measure(text[..middle], paint) <= maxWidth)
            {
                best = middle;
                low = middle + 1;
            }
            else
            {
                high = middle - 1;
            }
        }

        return best;
    }

    private static string Ellipsize(
        string text,
        float maxWidth,
        SKPaint paint,
        TextRenderer renderer)
    {
        if (renderer.Measure(text + Ellipsis, paint) <= maxWidth)
        {
            return text + Ellipsis;
        }

        int length = text.Length;

        while (length > 0 && renderer.Measure(text[..length] + Ellipsis, paint) > maxWidth)
        {
            length--;
        }

        return length == 0 ? Ellipsis : text[..length] + Ellipsis;
    }

    private static SKPaint CreateTextPaint(SKTypeface typeface, float size, SKColor color) =>
        new()
        {
            Typeface = typeface,
            TextSize = size,
            Color = color,
            IsAntialias = true,
        };

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (IOException)
        {
            // The temporary file is left for the OS to reclaim.
        }
        catch (UnauthorizedAccessException)
        {
            // Same.
        }
    }

    /// <summary>
    /// Measures and draws text with per-run fallback fonts. Inventory names are
    /// free-form Unicode and the document typeface does not cover every script,
    /// so a character the primary face cannot render is looked up through the
    /// system font manager.
    /// </summary>
    /// <remarks>
    /// Runs are plain left-to-right segments; complex shaping (Arabic joining,
    /// Indic reordering, bidirectional text) is not applied. Fallback typefaces
    /// are owned by <see cref="SKFontManager"/> and are never disposed here.
    /// </remarks>
    private sealed class TextRenderer
    {
        private readonly SKFontManager _fontManager;
        private readonly Dictionary<(SKTypeface Primary, int Codepoint), SKTypeface> _fallbacks = [];

        public TextRenderer(SKFontManager fontManager)
        {
            _fontManager = fontManager;
        }

        public float Measure(string text, SKPaint paint)
        {
            if (string.IsNullOrEmpty(text))
            {
                return 0f;
            }

            SKTypeface primary = paint.Typeface ?? SKTypeface.Default;
            SKTypeface? original = paint.Typeface;
            float width = 0f;

            foreach (TextRun run in Split(text, primary))
            {
                paint.Typeface = run.Typeface;
                width += paint.MeasureText(run.Text);
            }

            paint.Typeface = original;
            return width;
        }

        public void Draw(SKCanvas canvas, string text, float x, float y, SKPaint paint)
        {
            if (string.IsNullOrEmpty(text))
            {
                return;
            }

            SKTypeface primary = paint.Typeface ?? SKTypeface.Default;
            SKTypeface? original = paint.Typeface;
            float cursor = x;

            foreach (TextRun run in Split(text, primary))
            {
                paint.Typeface = run.Typeface;
                canvas.DrawText(run.Text, cursor, y, paint);
                cursor += paint.MeasureText(run.Text);
            }

            paint.Typeface = original;
        }

        private IReadOnlyList<TextRun> Split(string text, SKTypeface primary)
        {
            // Fast path: the common case is text the primary face can render.
            if (primary.ContainsGlyphs(text))
            {
                return [new TextRun(text, primary)];
            }

            List<TextRun> runs = [];
            StringBuilder buffer = new();
            SKTypeface? current = null;

            foreach (Rune rune in text.EnumerateRunes())
            {
                SKTypeface resolved = Resolve(rune.Value, primary);

                if (current is not null && !ReferenceEquals(current, resolved))
                {
                    runs.Add(new TextRun(buffer.ToString(), current));
                    buffer.Clear();
                }

                current = resolved;
                buffer.Append(rune.ToString());
            }

            if (current is not null)
            {
                runs.Add(new TextRun(buffer.ToString(), current));
            }

            return runs;
        }

        private SKTypeface Resolve(int codepoint, SKTypeface primary)
        {
            if (primary.ContainsGlyph(codepoint))
            {
                return primary;
            }

            (SKTypeface Primary, int Codepoint) key = (primary, codepoint);

            if (!_fallbacks.TryGetValue(key, out SKTypeface? resolved))
            {
                resolved = _fontManager.MatchCharacter(codepoint) ?? primary;
                _fallbacks[key] = resolved;
            }

            return resolved;
        }

        private readonly record struct TextRun(string Text, SKTypeface Typeface);
    }

    /// <summary>
    /// Owns the typefaces used by one document. A typeface obtained from the
    /// system is disposed with the document; the shared default typeface is not.
    /// </summary>
    private sealed class ReportFonts : IDisposable
    {
        private readonly bool _ownsBody;
        private readonly bool _ownsBold;

        public ReportFonts()
        {
            SKTypeface? body = SKTypeface.FromFamilyName("DejaVu Sans")
                ?? SKTypeface.FromFamilyName("Liberation Sans")
                ?? SKTypeface.FromFamilyName("Arial");

            if (body is null)
            {
                Body = SKTypeface.Default;
            }
            else
            {
                Body = body;
                _ownsBody = true;
            }

            SKTypeface? bold = SKTypeface.FromFamilyName(Body.FamilyName, SKFontStyle.Bold);

            if (bold is null || ReferenceEquals(bold, Body))
            {
                Bold = Body;
            }
            else
            {
                Bold = bold;
                _ownsBold = true;
            }
        }

        public SKTypeface Body { get; }

        public SKTypeface Bold { get; }

        public void Dispose()
        {
            if (_ownsBold)
            {
                Bold.Dispose();
            }

            if (_ownsBody)
            {
                Body.Dispose();
            }
        }
    }
}
