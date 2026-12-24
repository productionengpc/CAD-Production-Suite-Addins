using System.Drawing;
using System.Globalization;
using System.Windows.Forms;

namespace SheetMetalDxfAddin;

public sealed class DxfPreviewSlide
{
    public string PartName { get; init; } = "";
    public double ThicknessMm { get; init; }
    public string NotchLabel { get; init; } = "";
    public string ProcessedDxf { get; init; } = "";
    public string? RawDxfForReferenceBends { get; init; }
    public DxfProcessResult Stats { get; init; } = new();
    public double UnitsPerMm { get; init; } = 1.0;
}

/// <summary>
/// Resizable full-size flat pattern DXF preview window for inspecting contours, holes,
/// bend lines, and cut bend notches before saving — supports both single-part and multi-part Prev/Next navigation.
/// </summary>
public sealed class DxfPreviewDialog : Form
{
    private readonly DxfPreviewControl _preview;
    private readonly Button _btnNextNotch;
    private readonly Button? _btnPrev;
    private readonly Button? _btnNext;
    private readonly Label? _lblPartInfo;

    private readonly int _totalCount;
    private readonly Func<int, DxfPreviewSlide>? _slideProvider;
    private int _currentIndex;

    public int CurrentIndex => _currentIndex;

    public DxfPreviewDialog(
        string partName,
        double thicknessMm,
        string processedDxf,
        string? rawDxfForReferenceBends,
        DxfProcessResult stats,
        double unitsPerMm)
        : this(
            totalCount: 1,
            startIndex: 0,
            slideProvider: _ => new DxfPreviewSlide
            {
                PartName = partName,
                ThicknessMm = thicknessMm,
                ProcessedDxf = processedDxf,
                RawDxfForReferenceBends = rawDxfForReferenceBends,
                Stats = stats,
                UnitsPerMm = unitsPerMm
            })
    {
    }

    public DxfPreviewDialog(
        int totalCount,
        int startIndex,
        Func<int, DxfPreviewSlide> slideProvider)
    {
        _totalCount = Math.Max(1, totalCount);
        _currentIndex = Math.Clamp(startIndex, 0, _totalCount - 1);
        _slideProvider = slideProvider;

        StartPosition = FormStartPosition.CenterParent;
        Size = new Size(980, 700);
        MinimumSize = new Size(660, 460);
        Font = new Font("Barlow", 9.5f);
        KeyPreview = true;

        var topBar = new Panel
        {
            Dock = DockStyle.Top,
            Height = 42,
            Padding = new Padding(8, 6, 8, 6)
        };

        int x = 8;
        if (_totalCount > 1)
        {
            _btnPrev = new Button { Text = "< Prev", Location = new Point(x, 7), Size = new Size(74, 27) };
            _btnPrev.Click += (_, _) => NavigateTo(_currentIndex - 1);
            topBar.Controls.Add(_btnPrev);
            x += 80;

            _btnNext = new Button { Text = "Next >", Location = new Point(x, 7), Size = new Size(74, 27) };
            _btnNext.Click += (_, _) => NavigateTo(_currentIndex + 1);
            topBar.Controls.Add(_btnNext);
            x += 86;
        }

        var btnFit = new Button { Text = "Fit View", Location = new Point(x, 7), Size = new Size(76, 27) };
        x += 82;
        var btnZoomIn = new Button { Text = "Zoom +", Location = new Point(x, 7), Size = new Size(68, 27) };
        x += 74;
        var btnZoomOut = new Button { Text = "Zoom -", Location = new Point(x, 7), Size = new Size(68, 27) };
        x += 74;
        _btnNextNotch = new Button
        {
            Text = "Inspect Notch",
            Location = new Point(x, 7),
            Size = new Size(106, 27)
        };
        x += 116;

        if (_totalCount > 1)
        {
            _lblPartInfo = new Label
            {
                Location = new Point(x, 11),
                Size = new Size(340, 20),
                Font = new Font("Barlow", 9.5f, FontStyle.Bold),
                AutoEllipsis = true,
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right
            };
            topBar.Controls.Add(_lblPartInfo);
        }

        var btnClose = new Button
        {
            Text = "Close",
            DialogResult = DialogResult.OK,
            Anchor = AnchorStyles.Top | AnchorStyles.Right,
            Location = new Point(topBar.Width - 88, 7),
            Size = new Size(80, 27)
        };

        _preview = new DxfPreviewControl
        {
            Dock = DockStyle.Fill
        };

        btnFit.Click += (_, _) => _preview.FitToView();
        btnZoomIn.Click += (_, _) => _preview.ZoomBy(1.3f);
        btnZoomOut.Click += (_, _) => _preview.ZoomBy(0.75f);
        _btnNextNotch.Click += (_, _) => _preview.ZoomToNextNotch();

        topBar.Controls.Add(btnFit);
        topBar.Controls.Add(btnZoomIn);
        topBar.Controls.Add(btnZoomOut);
        topBar.Controls.Add(_btnNextNotch);
        topBar.Controls.Add(btnClose);

        Controls.Add(_preview);
        Controls.Add(topBar);
        CancelButton = btnClose;

        KeyDown += (_, e) =>
        {
            if (_totalCount > 1 && e.KeyCode == Keys.Left)
            {
                NavigateTo(_currentIndex - 1);
                e.Handled = true;
            }
            else if (_totalCount > 1 && e.KeyCode == Keys.Right)
            {
                NavigateTo(_currentIndex + 1);
                e.Handled = true;
            }
        };

        Shown += (_, _) => LoadSlide(_currentIndex);
    }

    private void NavigateTo(int targetIndex)
    {
        if (_totalCount <= 1) return;
        int wrapped = ((targetIndex % _totalCount) + _totalCount) % _totalCount;
        LoadSlide(wrapped);
    }

    private void LoadSlide(int index)
    {
        if (_slideProvider is null) return;
        _currentIndex = Math.Clamp(index, 0, _totalCount - 1);

        try
        {
            Cursor = Cursors.WaitCursor;
            _preview.SetStatusMessage($"Loading preview {_currentIndex + 1} / {_totalCount}...");
            _preview.Refresh();

            DxfPreviewSlide slide = _slideProvider(_currentIndex);

            string notchText = string.IsNullOrEmpty(slide.NotchLabel) ? "" : $" | Notch: {slide.NotchLabel}";
            Text = _totalCount > 1
                ? string.Format(
                    CultureInfo.InvariantCulture,
                    "DXF Preview [{0}/{1}] - {2} ({3:0.###} mm{4})",
                    _currentIndex + 1,
                    _totalCount,
                    slide.PartName,
                    slide.ThicknessMm,
                    notchText)
                : string.Format(
                    CultureInfo.InvariantCulture,
                    "DXF Preview - {0} ({1:0.###} mm)",
                    slide.PartName,
                    slide.ThicknessMm);

            if (_lblPartInfo is not null)
            {
                _lblPartInfo.Text = string.Format(
                    CultureInfo.InvariantCulture,
                    "{0}/{1}: {2} ({3:0.###} mm{4})",
                    _currentIndex + 1,
                    _totalCount,
                    slide.PartName,
                    slide.ThicknessMm,
                    notchText);
            }

            _preview.LoadPreview(
                slide.ProcessedDxf,
                slide.RawDxfForReferenceBends,
                slide.Stats,
                slide.UnitsPerMm,
                preserveViewIfPossible: false);

            _btnNextNotch.Enabled = _preview.NotchFocusCount > 0;
        }
        catch (Exception ex)
        {
            _preview.SetStatusMessage($"Preview error: {ex.Message}");
            _btnNextNotch.Enabled = false;
        }
        finally
        {
            Cursor = Cursors.Default;
        }
    }
}
