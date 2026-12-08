using System.Diagnostics;
using System.Drawing.Imaging;
using System.Globalization;
using System.Runtime.InteropServices;
using Mandelbrot.Core;

namespace Mandelbrot.App;

internal sealed class MainForm : Form
{
    private static readonly Color Canvas = Color.Navy;
    private static readonly Color TextColor = Color.White;

    private readonly ComboBox _rendererPicker = new();
    private readonly NumericUpDown _widthInput = new();
    private readonly NumericUpDown _heightInput = new();
    private readonly NumericUpDown _iterationInput = new();
    private readonly NumericUpDown _threadInput = new();
    private readonly ComboBox _colorModePicker = new();
    private readonly CheckBox _smoothInput = new();
    private readonly Button _startColorButton = new();
    private readonly Button _endColorButton = new();
    private readonly Button _insideColorButton = new();
    private readonly Label _lastTimeLabel = new();
    private readonly Label _averageTimeLabel = new();
    private readonly Label _statusLabel = new();
    private readonly Label _previewInfoLabel = new();
    private readonly Label _previewPlaceholder = new();
    private readonly ProgressBar _progressBar = new();
    private readonly PictureBox _preview = new();
    private readonly DataGridView _benchmarkGrid = new();
    private readonly DataGridView _benchmarkSummaryGrid = new();
    private readonly GroupBox _colorCard = new();
    private readonly TableLayoutPanel _colorContents = new();
    private readonly Panel _gradientOptionsPanel = new();
    private readonly Panel _bandOptionsPanel = new();
    private readonly Button[] _iterationBandButtons = [new(), new(), new(), new(), new()];
    private readonly SplitContainer _splitContainer = new();
    private readonly Button _renderButton;
    private readonly Button _benchmarkButton;
    private readonly Button _saveImageButton;
    private readonly Button _cancelButton;
    private readonly TabControl _tabs = new();
    private readonly Dictionary<RendererKind, Queue<TimeSpan>> _recentRuns = new();
    private readonly Dictionary<RendererKind, TimeSpan> _lastRuns = new();
    private List<BenchmarkResult> _benchmarkResults = [];
    private CancellationTokenSource? _workCancellation;

    private int _startColor = Color.FromArgb(255, 13, 148, 176).ToArgb();
    private int _endColor = Color.FromArgb(255, 255, 160, 92).ToArgb();
    private int _interiorColor = Color.Black.ToArgb();
    private IterationBandColors _iterationBandColors = new(
        Color.FromArgb(255, 13, 148, 176).ToArgb(),
        Color.FromArgb(255, 55, 112, 208).ToArgb(),
        Color.FromArgb(255, 133, 83, 190).ToArgb(),
        Color.FromArgb(255, 221, 78, 145).ToArgb(),
        Color.FromArgb(255, 255, 160, 92).ToArgb());
    private bool _isBusy;

    public MainForm()
    {
        Text = "Mandelbrot · Fraktale metodą iteracyjną";
        StartPosition = FormStartPosition.CenterScreen;
        MinimumSize = new Size(1120, 740);
        Size = new Size(1450, 900);
        BackColor = Canvas;
        ForeColor = TextColor;
        DoubleBuffered = true;

        _renderButton = CreateButton("Generuj obraz");
        _benchmarkButton = CreateButton("Uruchom benchmark");
        _saveImageButton = CreateButton("Zapisz BMP");
        _cancelButton = CreateButton("Przerwij");

        ConfigureInputs();
        Controls.Add(BuildLayout());
        PopulateRendererChoices();
        UpdatePaletteButtons();
        UpdateMetricLabels();
        UpdateButtons();

        _renderButton.Click += async (_, _) => await RenderCurrentAsync();
        _benchmarkButton.Click += async (_, _) => await RunBenchmarkAsync();
        _saveImageButton.Click += (_, _) => SaveBitmap();
        _cancelButton.Click += (_, _) => _workCancellation?.Cancel();
        _rendererPicker.SelectedIndexChanged += (_, _) => UpdateMetricLabels();
        _colorModePicker.SelectedIndexChanged += (_, _) => UpdateColorModeControls();
        _startColorButton.Click += (_, _) => ChooseColor("Kolor początkowy", ref _startColor);
        _endColorButton.Click += (_, _) => ChooseColor("Kolor końcowy", ref _endColor);
        _insideColorButton.Click += (_, _) => ChooseColor("Kolor wnętrza zbioru", ref _interiorColor);
        for (var index = 0; index < _iterationBandButtons.Length; index++)
        {
            var bandIndex = index;
            _iterationBandButtons[bandIndex].Click += (_, _) => ChooseIterationBandColor(bandIndex);
        }
        FormClosing += (_, _) => _workCancellation?.Cancel();
        Shown += (_, _) => ConfigureSplitContainer();
    }

    private Control BuildLayout()
    {
        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 3,
            BackColor = Canvas,
            Padding = new Padding(20, 14, 20, 14)
        };
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 72));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 35));
        root.Controls.Add(BuildHeader(), 0, 0);

        var split = _splitContainer;
        split.Dock = DockStyle.Fill;
        split.Orientation = Orientation.Vertical;
        split.FixedPanel = FixedPanel.Panel1;
        split.IsSplitterFixed = false;
        split.BackColor = Canvas;
        split.BorderStyle = BorderStyle.None;
        split.Panel1.Padding = new Padding(0, 4, 16, 0);
        split.Panel2.Padding = new Padding(0, 4, 0, 0);
        split.Panel1.Controls.Add(BuildSettingsPanel());
        split.Panel2.Controls.Add(BuildWorkspacePanel());
        root.Controls.Add(split, 0, 1);
        root.Controls.Add(BuildStatusBar(), 0, 2);
        return root;
    }

    private void ConfigureSplitContainer()
    {
        var split = _splitContainer;
        var minimumFirstPanel = 310;
        var minimumSecondPanel = 540;
        var usableWidth = split.ClientSize.Width - split.SplitterWidth;
        if (usableWidth < minimumFirstPanel + minimumSecondPanel)
            return;

        // The form's layout has assigned the split container its real width by Shown.
        // Set the divider first, then apply panel minimums that fit that divider.
        split.SplitterDistance = Math.Clamp(340, minimumFirstPanel, usableWidth - minimumSecondPanel);
        split.Panel1MinSize = minimumFirstPanel;
        split.Panel2MinSize = minimumSecondPanel;
    }

    private Control BuildHeader()
    {
        var heading = new Label
        {
            Dock = DockStyle.Fill,
            Text = $"Fraktal Mandelbrota     Procesory logiczne: {Environment.ProcessorCount}",
            ForeColor = TextColor,
            TextAlign = ContentAlignment.MiddleLeft
        };
        return heading;
    }

    private Control BuildSettingsPanel()
    {
        var scroll = new Panel { Dock = DockStyle.Fill, AutoScroll = true, BackColor = Canvas };
        var content = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            AutoSize = true,
            BackColor = Canvas,
            Padding = new Padding(0, 0, 4, 8)
        };

        var algorithmCard = CreateGroupBox("Algorytm", 70);
        _rendererPicker.DropDownStyle = ComboBoxStyle.DropDownList;
        StyleCombo(_rendererPicker);
        AddGroupContent(algorithmCard, _rendererPicker);
        AddCard(content, algorithmCard);

        var geometryCard = CreateGroupBox("Obraz i obliczenia", 188);
        var geometry = CreateSettingsTable(5);
        AddPairRow(geometry, 0, "Szerokość", _widthInput, "Wysokość", _heightInput);
        AddPairRow(geometry, 2, "Limit iteracji", _iterationInput, "Liczba wątków", _threadInput);
        var threadNote = PlainLabel($"Domyślnie: {MandelbrotRenderer.LogicalProcessorCount} wątków. Zakres: 1–64.");
        geometry.Controls.Add(threadNote, 0, 4);
        geometry.SetColumnSpan(threadNote, 2);
        AddGroupContent(geometryCard, geometry);
        AddCard(content, geometryCard);

        _colorCard.Text = "Kolory";
        _colorCard.Width = 300;
        _colorCard.Height = 280;
        _colorCard.ForeColor = TextColor;
        _colorCard.BackColor = Canvas;
        _colorCard.Padding = new Padding(8);
        _colorCard.Margin = new Padding(0, 0, 0, 8);

        var colors = _colorContents;
        colors.Dock = DockStyle.Fill;
        colors.ColumnCount = 2;
        colors.RowCount = 4;
        colors.BackColor = Canvas;
        colors.Padding = new Padding(2);
        colors.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        colors.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        colors.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
        colors.RowStyles.Add(new RowStyle(SizeType.Absolute, 136));
        colors.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
        colors.RowStyles.Add(new RowStyle(SizeType.Absolute, 32));

        _colorModePicker.Items.AddRange(["Gradient", "Kolory przedziałów — co 20% limitu"]);
        _colorModePicker.SelectedIndex = 0;
        StyleCombo(_colorModePicker);
        AddTableRow(colors, 0, "Tryb kolorowania", _colorModePicker);

        var optionsHost = new Panel { Dock = DockStyle.Fill, BackColor = Canvas };
        _gradientOptionsPanel.Dock = DockStyle.Fill;
        _gradientOptionsPanel.BackColor = Canvas;
        var gradientOptions = CreateSettingsTable(2);
        AddTableRow(gradientOptions, 0, "Początek gradientu", _startColorButton);
        AddTableRow(gradientOptions, 1, "Koniec gradientu", _endColorButton);
        _gradientOptionsPanel.Controls.Add(gradientOptions);

        _bandOptionsPanel.Dock = DockStyle.Fill;
        _bandOptionsPanel.BackColor = Canvas;
        var bandOptions = CreateSettingsTable(5);
        for (var index = 0; index < _iterationBandButtons.Length; index++)
        {
            var startPercent = index * 20;
            var endPercent = (index + 1) * 20;
            AddTableRow(bandOptions, index, $"{startPercent}–{endPercent}% limitu", _iterationBandButtons[index]);
            _iterationBandButtons[index].Margin = new Padding(1);
        }
        _bandOptionsPanel.Controls.Add(bandOptions);
        optionsHost.Controls.Add(_gradientOptionsPanel);
        optionsHost.Controls.Add(_bandOptionsPanel);
        colors.Controls.Add(optionsHost, 0, 1);
        colors.SetColumnSpan(optionsHost, 2);

        AddTableRow(colors, 2, "Wnętrze zbioru", _insideColorButton);
        _smoothInput.Text = "Wygładzanie gradientu";
        _smoothInput.Checked = true;
        _smoothInput.Dock = DockStyle.Fill;
        colors.Controls.Add(_smoothInput, 0, 3);
        colors.SetColumnSpan(_smoothInput, 2);
        AddGroupContent(_colorCard, colors);
        AddCard(content, _colorCard);
        UpdatePaletteButtons();
        UpdateColorModeControls();

        var statsCard = CreateGroupBox("Czas wykonania", 92);
        var metrics = CreateSettingsTable(2);
        AddTableRow(metrics, 0, "Ostatnie", _lastTimeLabel);
        AddTableRow(metrics, 1, "Średnia z 5", _averageTimeLabel);
        AddGroupContent(statsCard, metrics);
        AddCard(content, statsCard);

        scroll.Controls.Add(content);
        return scroll;
    }

    private Control BuildWorkspacePanel()
    {
        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 3,
            BackColor = Canvas
        };
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 54));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 52));

        var actions = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = true,
            BackColor = Canvas,
            Padding = new Padding(0, 2, 0, 4)
        };
        actions.Controls.AddRange([_renderButton, _benchmarkButton, _saveImageButton, _cancelButton]);
        layout.Controls.Add(actions, 0, 0);

        _tabs.Dock = DockStyle.Fill;
        _tabs.Appearance = TabAppearance.Normal;
        _tabs.SizeMode = TabSizeMode.Normal;
        _tabs.Controls.Add(BuildPreviewTab());
        _tabs.Controls.Add(BuildBenchmarkTab());
        layout.Controls.Add(_tabs, 0, 1);

        var footer = new Panel { Dock = DockStyle.Fill, BackColor = Canvas, Padding = new Padding(0, 6, 0, 0) };
        _previewInfoLabel.Dock = DockStyle.Fill;
        _previewInfoLabel.ForeColor = TextColor;
        _previewInfoLabel.TextAlign = ContentAlignment.MiddleLeft;
        footer.Controls.Add(_previewInfoLabel);
        layout.Controls.Add(footer, 0, 2);
        return layout;
    }

    private TabPage BuildPreviewTab()
    {
        var page = new TabPage("Podgląd") { BackColor = Canvas, ForeColor = TextColor, Padding = new Padding(4) };
        var frame = new Panel { Dock = DockStyle.Fill, BackColor = Canvas };
        _preview.Dock = DockStyle.Fill;
        _preview.BackColor = Canvas;
        _preview.SizeMode = PictureBoxSizeMode.Zoom;
        frame.Controls.Add(_preview);
        _previewPlaceholder.Text = "Ustaw parametry i wybierz Generuj obraz.";
        _previewPlaceholder.Dock = DockStyle.Fill;
        _previewPlaceholder.TextAlign = ContentAlignment.MiddleCenter;
        _previewPlaceholder.ForeColor = TextColor;
        frame.Controls.Add(_previewPlaceholder);
        page.Controls.Add(frame);
        return page;
    }

    private TabPage BuildBenchmarkTab()
    {
        var page = new TabPage("Benchmark") { BackColor = Canvas, ForeColor = TextColor, Padding = new Padding(4) };
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 4, ColumnCount = 1, BackColor = Canvas };
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 52));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 132));
        var note = new Label
        {
            Dock = DockStyle.Fill,
            Text = "Każdy wynik to średnia z 5 pomiarów (po rozgrzewce). 3 zestawy · 2 biblioteki · 1, 2, 4, 8, 16, 32, 64 wątki.",
            ForeColor = TextColor,
            TextAlign = ContentAlignment.MiddleLeft
        };
        layout.Controls.Add(note, 0, 0);
        ConfigureBenchmarkGrid();
        layout.Controls.Add(_benchmarkGrid, 0, 1);
        var summaryTitle = new Label
        {
            Dock = DockStyle.Fill,
            Text = "Podsumowanie — średnia ze wszystkich wątków i 5 prób",
            ForeColor = TextColor,
            TextAlign = ContentAlignment.MiddleLeft
        };
        layout.Controls.Add(summaryTitle, 0, 2);
        ConfigureBenchmarkSummaryGrid();
        layout.Controls.Add(_benchmarkSummaryGrid, 0, 3);
        page.Controls.Add(layout);
        return page;
    }

    private Control BuildStatusBar()
    {
        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            BackColor = Canvas,
            Padding = new Padding(0, 4, 0, 0)
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 220));
        //_statusLabel.Text = "Gotowy. Wybierz ustawienia i kliknij Generuj obraz.";
        _statusLabel.Dock = DockStyle.Fill;
        _statusLabel.ForeColor = TextColor;
        _statusLabel.TextAlign = ContentAlignment.MiddleLeft;
        _progressBar.Dock = DockStyle.Fill;
        _progressBar.Style = ProgressBarStyle.Continuous;
        layout.Controls.Add(_statusLabel, 0, 0);
        layout.Controls.Add(_progressBar, 1, 0);
        return layout;
    }

    private void ConfigureInputs()
    {
        ConfigureNumber(_widthInput, 320, 4096, 4);
        ConfigureNumber(_heightInput, 240, 2160, 2);
        ConfigureNumber(_iterationInput, 20, 4000, 20);
        ConfigureNumber(_threadInput, 1, 64, 1);
        _widthInput.Value = 960;
        _heightInput.Value = 640;
        _iterationInput.Value = 50;
        _threadInput.Value = MandelbrotRenderer.LogicalProcessorCount;
        StyleCombo(_rendererPicker);
    }

    private void PopulateRendererChoices()
    {
        _rendererPicker.Items.Add(new RendererChoice(RendererKind.Managed, "C# · biblioteka SIMD"));
        if (MandelbrotRenderer.IsAssemblyAvailable)
            _rendererPicker.Items.Add(new RendererChoice(RendererKind.Assembly, "ASM x64 · AVX2"));
        else
            _rendererPicker.Items.Add(new RendererChoice(RendererKind.Assembly, "ASM x64 · AVX2 (niedostępny)"));
        _rendererPicker.SelectedIndex = 0;
    }

    private void ConfigureBenchmarkGrid()
    {
        ConfigureDataGrid(_benchmarkGrid);
        _benchmarkGrid.Columns.Add("Library", "Biblioteka");
        _benchmarkGrid.Columns.Add("Resolution", "Rozdzielczość");
        _benchmarkGrid.Columns.Add("Iterations", "Iteracje");
        _benchmarkGrid.Columns.Add("Threads", "Wątki");
        _benchmarkGrid.Columns.Add("Samples", "Próby");
        _benchmarkGrid.Columns.Add("Average", "Średni czas");
    }

    private void ConfigureBenchmarkSummaryGrid()
    {
        ConfigureDataGrid(_benchmarkSummaryGrid);
        _benchmarkSummaryGrid.Columns.Add("Dataset", "Rozdzielczość · max iteracji");
        _benchmarkSummaryGrid.Columns.Add("Managed", "C# · SIMD — średnia");
        _benchmarkSummaryGrid.Columns.Add("Assembly", "ASM x64 · AVX2 — średnia");
        _benchmarkSummaryGrid.Columns.Add("Samples", "Pomiary C# / ASM");
    }

    private static void ConfigureDataGrid(DataGridView grid)
    {
        grid.Dock = DockStyle.Fill;
        grid.RowHeadersVisible = false;
        grid.AllowUserToAddRows = false;
        grid.AllowUserToDeleteRows = false;
        grid.AllowUserToResizeRows = false;
        grid.ReadOnly = true;
        grid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
        grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        grid.BackgroundColor = SystemColors.Window;
        grid.ForeColor = SystemColors.ControlText;
        grid.DefaultCellStyle.ForeColor = SystemColors.ControlText;
        grid.DefaultCellStyle.SelectionBackColor = SystemColors.Highlight;
        grid.DefaultCellStyle.SelectionForeColor = SystemColors.HighlightText;
        grid.ColumnHeadersDefaultCellStyle.ForeColor = SystemColors.ControlText;
        grid.EnableHeadersVisualStyles = true;
    }

    private async Task RenderCurrentAsync()
    {
        if (_isBusy)
            return;

        var choice = SelectedChoice();
        if (choice.Kind == RendererKind.Assembly && !MandelbrotRenderer.IsAssemblyAvailable)
        {
            MessageBox.Show(this, "Biblioteka ASM AVX2 nie jest dostępna. Zbuduj aplikację skryptem build.ps1 na komputerze z procesorem x64 obsługującym AVX2.", "Brak biblioteki ASM", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        var settings = CaptureSettings();
        _workCancellation = new CancellationTokenSource();
        SetBusy(true, "Generowanie obrazu…");
        var progress = new Progress<int>(value =>
        {
            if (IsDisposed || Disposing)
                return;
            _progressBar.Value = Math.Clamp(value, 0, 100);
            _statusLabel.Text = $"Generowanie obrazu… {value}%";
        });

        try
        {
            var stopwatch = Stopwatch.StartNew();
            var pixels = await Task.Run(
                () => MandelbrotRenderer.Render(settings, choice.Kind, _workCancellation.Token, progress),
                _workCancellation.Token);
            stopwatch.Stop();
            if (IsDisposed || Disposing)
                return;

            ShowImage(pixels, settings);
            RecordRun(choice.Kind, stopwatch.Elapsed);
            _statusLabel.Text = $"Gotowy · {choice.Name} · {FormatDuration(stopwatch.Elapsed)}";
            _progressBar.Value = 100;
        }
        catch (OperationCanceledException)
        {
            if (!IsDisposed && !Disposing)
                _statusLabel.Text = "Generowanie przerwane.";
        }
        catch (Exception ex)
        {
            if (!IsDisposed && !Disposing)
            {
                _statusLabel.Text = "Nie udało się wygenerować obrazu.";
                MessageBox.Show(this, ex.Message, "Błąd renderowania", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }
        finally
        {
            FinishWork();
        }
    }

    private async Task RunBenchmarkAsync()
    {
        if (_isBusy)
            return;
        if (!MandelbrotRenderer.IsAssemblyAvailable)
        {
            MessageBox.Show(this, "Pełny benchmark wymaga biblioteki MandelbrotAsm.dll oraz procesora AVX2. Zbuduj aplikację przez build.ps1.", "Benchmark niedostępny", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        var startColor = _startColor;
        var endColor = _endColor;
        var interiorColor = _interiorColor;
        var smoothColoring = _smoothInput.Checked;
        var colorMappingMode = SelectedColorMappingMode();
        var iterationBandColors = _iterationBandColors;
        _workCancellation = new CancellationTokenSource();
        _benchmarkResults = [];
        _benchmarkGrid.Rows.Clear();
        _benchmarkSummaryGrid.Rows.Clear();
        _tabs.SelectedIndex = 1;
        SetBusy(true, "Przygotowanie benchmarku…");
        var progress = new Progress<BenchmarkProgress>(value =>
        {
            if (IsDisposed || Disposing)
                return;
            _progressBar.Value = value.Total == 0 ? 0 : Math.Clamp(value.Completed * 100 / value.Total, 0, 100);
            _statusLabel.Text = $"Benchmark {value.Completed}/{value.Total} · {value.Message}";
        });

        try
        {
            var results = await Task.Run(
                () => BenchmarkRunner.Run(startColor, endColor, interiorColor, smoothColoring, colorMappingMode, iterationBandColors, _workCancellation.Token, progress),
                _workCancellation.Token);
            if (IsDisposed || Disposing)
                return;

            _benchmarkResults = results.ToList();
            FillBenchmarkGrid();
            FillBenchmarkSummaryGrid();
            _statusLabel.Text = $"Benchmark zakończony · {_benchmarkResults.Count} kombinacji · {_benchmarkResults.Count * 5} pomiarów";
            _progressBar.Value = 100;
        }
        catch (OperationCanceledException)
        {
            if (!IsDisposed && !Disposing)
                _statusLabel.Text = "Benchmark przerwany. Nie zapisano niepełnego zestawu wyników.";
        }
        catch (Exception ex)
        {
            if (!IsDisposed && !Disposing)
            {
                _statusLabel.Text = "Nie udało się wykonać benchmarku.";
                MessageBox.Show(this, ex.Message, "Błąd benchmarku", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }
        finally
        {
            FinishWork();
        }
    }

    private void ShowImage(int[] pixels, RenderSettings settings)
    {
        var bitmap = new Bitmap(settings.Width, settings.Height, PixelFormat.Format32bppArgb);
        var bounds = new Rectangle(0, 0, settings.Width, settings.Height);
        var data = bitmap.LockBits(bounds, ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
        try
        {
            for (var y = 0; y < settings.Height; y++)
                Marshal.Copy(pixels, y * settings.Width, IntPtr.Add(data.Scan0, y * data.Stride), settings.Width);
        }
        finally
        {
            bitmap.UnlockBits(data);
        }

        var previous = _preview.Image;
        _preview.Image = bitmap;
        _previewPlaceholder.Visible = false;
        previous?.Dispose();
        var colorDescription = settings.ColorMappingMode == ColorMappingMode.IterationBands ? "5 kolorów zakresowych" : "gradient";
        _previewInfoLabel.Text = $"{settings.Width:N0} × {settings.Height:N0} px    ·    limit {settings.MaxIterations:N0}    ·    {settings.ThreadCount} wątków    ·    {colorDescription}";
    }

    private void RecordRun(RendererKind kind, TimeSpan elapsed)
    {
        _lastRuns[kind] = elapsed;
        if (!_recentRuns.TryGetValue(kind, out var history))
        {
            history = new Queue<TimeSpan>(5);
            _recentRuns[kind] = history;
        }

        history.Enqueue(elapsed);
        while (history.Count > 5)
            history.Dequeue();
        UpdateMetricLabels();
    }

    private void UpdateMetricLabels()
    {
        if (_lastTimeLabel is null || _averageTimeLabel is null || _rendererPicker is null)
            return;

        var kind = _rendererPicker.SelectedItem is RendererChoice choice ? choice.Kind : RendererKind.Managed;
        _lastTimeLabel.Text = _lastRuns.TryGetValue(kind, out var last) ? FormatDuration(last) : "—";
        if (_recentRuns.TryGetValue(kind, out var history) && history.Count > 0)
            _averageTimeLabel.Text = FormatDuration(TimeSpan.FromTicks((long)history.Average(value => value.Ticks))) + $"  ({history.Count}/5)";
        else
            _averageTimeLabel.Text = "—";
    }

    private RenderSettings CaptureSettings() => new(
        (int)_widthInput.Value - (int)_widthInput.Value % 4,
        (int)_heightInput.Value - (int)_heightInput.Value % 2,
        (int)_iterationInput.Value,
        (int)_threadInput.Value,
        _startColor,
        _endColor,
        _interiorColor,
        _smoothInput.Checked,
        SelectedColorMappingMode(),
        _iterationBandColors);

    private ColorMappingMode SelectedColorMappingMode() =>
        _colorModePicker.SelectedIndex == 1 ? ColorMappingMode.IterationBands : ColorMappingMode.Gradient;

    private RendererChoice SelectedChoice() => _rendererPicker.SelectedItem as RendererChoice ?? new(RendererKind.Managed, "C# · biblioteka SIMD");

    private void FillBenchmarkGrid()
    {
        _benchmarkGrid.Rows.Clear();
        foreach (var result in _benchmarkResults)
        {
            _benchmarkGrid.Rows.Add(
                result.Library,
                $"{result.Width} × {result.Height}",
                result.MaxIterations.ToString(CultureInfo.InvariantCulture),
                result.ThreadCount.ToString(CultureInfo.InvariantCulture),
                result.Samples.ToString(CultureInfo.InvariantCulture),
                FormatDuration(TimeSpan.FromMilliseconds(result.AverageMilliseconds)));
        }
    }

    private void FillBenchmarkSummaryGrid()
    {
        _benchmarkSummaryGrid.Rows.Clear();
        foreach (var dataset in BenchmarkDataset.Standard)
            AddBenchmarkSummaryRow(
                $"{dataset.Width} × {dataset.Height} · max {dataset.MaxIterations}",
                _benchmarkResults.Where(result => result.Dataset == dataset.Name));

        AddBenchmarkSummaryRow("Wszystkie zestawy", _benchmarkResults);
    }

    private void AddBenchmarkSummaryRow(string name, IEnumerable<BenchmarkResult> results)
    {
        var rows = results.ToList();
        var managed = AverageMeasuredMilliseconds(rows, "C# · SIMD");
        var assembly = AverageMeasuredMilliseconds(rows, "ASM x64 · AVX2");
        var managedSamples = rows.Where(result => result.Library == "C# · SIMD").Sum(result => result.Samples);
        var assemblySamples = rows.Where(result => result.Library == "ASM x64 · AVX2").Sum(result => result.Samples);
        _benchmarkSummaryGrid.Rows.Add(
            name,
            managed.HasValue ? FormatDuration(TimeSpan.FromMilliseconds(managed.Value)) : "—",
            assembly.HasValue ? FormatDuration(TimeSpan.FromMilliseconds(assembly.Value)) : "—",
            $"{managedSamples.ToString(CultureInfo.InvariantCulture)} / {assemblySamples.ToString(CultureInfo.InvariantCulture)}");
    }

    private static double? AverageMeasuredMilliseconds(IEnumerable<BenchmarkResult> results, string library)
    {
        var matching = results.Where(result => result.Library == library).ToList();
        var samples = matching.Sum(result => result.Samples);
        return samples == 0
            ? null
            : matching.Sum(result => result.AverageMilliseconds * result.Samples) / samples;
    }

    private void SaveBitmap()
    {
        if (_preview.Image is null)
        {
            MessageBox.Show(this, "Najpierw wygeneruj fraktal.", "Brak obrazu", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        using var dialog = new SaveFileDialog
        {
            Title = "Zapisz fraktal jako BMP",
            Filter = "Bitmapa BMP (*.bmp)|*.bmp",
            FileName = "mandelbrot.bmp",
            AddExtension = true,
            DefaultExt = "bmp"
        };
        if (dialog.ShowDialog(this) == DialogResult.OK)
            _preview.Image.Save(dialog.FileName, ImageFormat.Bmp);
    }

    private static string FormatDuration(TimeSpan duration)
    {
        if (duration.TotalSeconds >= 1)
            return $"{duration.TotalSeconds:0.000} s";
        if (duration.TotalMilliseconds >= 1)
            return $"{duration.TotalMilliseconds:0.00} ms";
        if (duration.TotalMilliseconds >= 0.001)
            return $"{duration.TotalMilliseconds * 1000:0.0} µs";
        return $"{duration.TotalMilliseconds * 1_000_000:0} ns";
    }

    private void ChooseColor(string title, ref int selectedColor)
    {
        using var dialog = new ColorDialog { Color = Color.FromArgb(selectedColor), FullOpen = true, AnyColor = true };
        if (dialog.ShowDialog(this) != DialogResult.OK)
            return;
        selectedColor = Color.FromArgb(255, dialog.Color).ToArgb();
        UpdatePaletteButtons();
    }

    private void UpdatePaletteButtons()
    {
        StyleSwatch(_startColorButton, _startColor);
        StyleSwatch(_endColorButton, _endColor);
        StyleSwatch(_insideColorButton, _interiorColor);
        for (var index = 0; index < _iterationBandButtons.Length; index++)
            StyleSwatch(_iterationBandButtons[index], _iterationBandColors[index]);
    }

    private void UpdateColorModeControls()
    {
        var useBands = _colorModePicker.SelectedIndex == 1;
        _gradientOptionsPanel.Visible = !useBands;
        _bandOptionsPanel.Visible = useBands;
        _smoothInput.Enabled = !useBands;
        if (_colorContents.RowStyles.Count > 1)
            _colorContents.RowStyles[1].Height = useBands ? 136 : 72;
        _colorCard.Height = useBands ? 280 : 216;
    }

    private void ChooseIterationBandColor(int index)
    {
        using var dialog = new ColorDialog { Color = Color.FromArgb(_iterationBandColors[index]), FullOpen = true, AnyColor = true };
        if (dialog.ShowDialog(this) != DialogResult.OK)
            return;

        var color = Color.FromArgb(255, dialog.Color).ToArgb();
        _iterationBandColors = index switch
        {
            0 => _iterationBandColors with { First = color },
            1 => _iterationBandColors with { Second = color },
            2 => _iterationBandColors with { Third = color },
            3 => _iterationBandColors with { Fourth = color },
            4 => _iterationBandColors with { Fifth = color },
            _ => throw new ArgumentOutOfRangeException(nameof(index))
        };
        UpdatePaletteButtons();
    }

    private static void StyleSwatch(Button button, int color)
    {
        button.Text = $"Wybierz…  #{color & 0xFFFFFF:X6}";
        button.AutoSize = true;
        button.Dock = DockStyle.Fill;
        button.ForeColor = SystemColors.ControlText;
        button.UseVisualStyleBackColor = true;
    }

    private void SetBusy(bool busy, string message)
    {
        _isBusy = busy;
        _statusLabel.Text = message;
        _progressBar.Value = 0;
        UpdateButtons();
    }

    private void FinishWork()
    {
        _workCancellation?.Dispose();
        _workCancellation = null;
        _isBusy = false;
        UpdateButtons();
    }

    private void UpdateButtons()
    {
        _renderButton.Enabled = !_isBusy;
        _benchmarkButton.Enabled = !_isBusy;
        _saveImageButton.Enabled = !_isBusy && _preview.Image is not null;
        _cancelButton.Visible = _isBusy;
        _cancelButton.Enabled = _isBusy;
    }

    private static GroupBox CreateGroupBox(string title, int height) => new()
    {
        Text = title,
        Width = 300,
        Height = height,
        ForeColor = TextColor,
        BackColor = Canvas,
        Padding = new Padding(8),
        Margin = new Padding(0, 0, 0, 8)
    };

    private static TableLayoutPanel CreateSettingsTable(int rows)
    {
        var table = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = rows,
            BackColor = Canvas,
            Padding = new Padding(2)
        };
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        for (var row = 0; row < rows; row++)
            table.RowStyles.Add(new RowStyle(SizeType.Percent, 100F / rows));
        return table;
    }

    private static void AddGroupContent(GroupBox group, Control content)
    {
        content.Dock = DockStyle.Fill;
        content.BackColor = Canvas;
        group.Controls.Add(content);
    }

    private static void AddPairRow(TableLayoutPanel table, int labelRow, string firstLabel, Control firstInput, string secondLabel, Control secondInput)
    {
        table.Controls.Add(PlainLabel(firstLabel), 0, labelRow);
        table.Controls.Add(PlainLabel(secondLabel), 1, labelRow);
        PrepareCell(firstInput);
        PrepareCell(secondInput);
        table.Controls.Add(firstInput, 0, labelRow + 1);
        table.Controls.Add(secondInput, 1, labelRow + 1);
    }

    private static void AddTableRow(TableLayoutPanel table, int row, string label, Control value)
    {
        table.Controls.Add(PlainLabel(label), 0, row);
        PrepareCell(value);
        table.Controls.Add(value, 1, row);
    }

    private static Label PlainLabel(string text) => new()
    {
        Text = text,
        Dock = DockStyle.Fill,
        ForeColor = TextColor,
        TextAlign = ContentAlignment.MiddleLeft,
        Margin = new Padding(3)
    };

    private static void PrepareCell(Control control)
    {
        control.Dock = DockStyle.Fill;
        control.Margin = new Padding(3);
    }

    private static void AddCard(FlowLayoutPanel parent, Control card) => parent.Controls.Add(card);

    private static void ConfigureNumber(NumericUpDown input, int minimum, int maximum, int increment)
    {
        input.Minimum = minimum;
        input.Maximum = maximum;
        input.Increment = increment;
        input.ForeColor = SystemColors.ControlText;
        input.ThousandsSeparator = false;
    }

    private static void StyleCombo(ComboBox combo)
    {
        combo.DropDownStyle = ComboBoxStyle.DropDownList;
        combo.DrawMode = DrawMode.OwnerDrawFixed;
        combo.BackColor = SystemColors.Window;
        combo.ForeColor = SystemColors.ControlText;
        combo.DrawItem += (_, e) =>
        {
            if (e.Index < 0)
                return;
            var selected = (e.State & DrawItemState.Selected) != 0;
            var background = selected ? SystemColors.Highlight : SystemColors.Window;
            var foreground = selected ? SystemColors.HighlightText : SystemColors.ControlText;
            using var backgroundBrush = new SolidBrush(background);
            using var foregroundBrush = new SolidBrush(foreground);
            e.Graphics.FillRectangle(backgroundBrush, e.Bounds);
            e.Graphics.DrawString(combo.GetItemText(combo.Items[e.Index]), e.Font ?? combo.Font, foregroundBrush, e.Bounds);
            e.DrawFocusRectangle();
        };
    }

    private static Button CreateButton(string text) => new()
    {
        Text = text,
        AutoSize = true,
        ForeColor = SystemColors.ControlText,
        UseVisualStyleBackColor = true,
        Margin = new Padding(3)
    };

    private sealed record RendererChoice(RendererKind Kind, string Name)
    {
        public override string ToString() => Name;
    }
}
