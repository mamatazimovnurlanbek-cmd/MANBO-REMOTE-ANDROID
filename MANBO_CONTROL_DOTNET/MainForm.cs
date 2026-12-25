using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.IO.Ports;
using System.Linq;
using System.Runtime.InteropServices;
using System.Speech.Recognition;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace ManboControl;

public sealed class MainForm : Form
{
    private static readonly Color Bg = Color.FromArgb(7, 19, 32);
    private static readonly Color Panel = Color.FromArgb(15, 35, 54);
    private static readonly Color PanelAlt = Color.FromArgb(22, 48, 70);
    private static readonly Color Border = Color.FromArgb(39, 72, 94);
    private static readonly Color TextMain = Color.FromArgb(239, 247, 252);
    private static readonly Color Muted = Color.FromArgb(145, 170, 190);
    private static readonly Color Teal = Color.FromArgb(64, 224, 193);
    private static readonly Color Blue = Color.FromArgb(64, 119, 170);
    private static readonly Color Lilac = Color.FromArgb(82, 80, 139);
    private static readonly Color Pink = Color.FromArgb(153, 76, 97);
    private static readonly Color Yellow = Color.FromArgb(137, 107, 48);
    private static readonly Color Green = Color.FromArgb(76, 177, 132);
    private static readonly Color Red = Color.FromArgb(205, 87, 96);

    private readonly BlockingCollection<CommandItem> _queue = new();
    private readonly Thread _serialThread;
    private readonly System.Windows.Forms.Timer _portTimer = new() { Interval = 3000 };
    private readonly string _settingsPath;
    private readonly ComboBox _ports = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 132 };
    private readonly Label _status = new() { AutoSize = false, ForeColor = Muted, Font = new Font("Segoe UI", 9.5f, FontStyle.Bold), TextAlign = ContentAlignment.MiddleLeft };
    private readonly Label _last = new() { AutoSize = false, ForeColor = Muted, Font = new Font("Segoe UI", 9.2f) };
    private readonly Label _voiceStatus = new() { AutoSize = false, ForeColor = Muted, Font = new Font("Segoe UI", 9.2f) };
    private readonly ManboButton _voiceButton;
    private readonly FlowLayoutPanel _leftFlow;
    private readonly FlowLayoutPanel _rightFlow;
    private readonly Panel _contentHost;
    private SpeechRecognitionEngine? _speech;
    private volatile bool _closing;
    private int _portScanBusy;

    private record CommandItem(string Port, byte Code, string Label);
    private sealed record SettingsModel(string? LastPort);

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr hIcon);

    public MainForm()
    {
        Text = "MANBO CONTROL 5.0  |  Робот-пёс";
        StartPosition = FormStartPosition.CenterScreen;
        MinimumSize = new Size(980, 700);
        Size = new Size(1280, 900);
        BackColor = Bg;
        ForeColor = TextMain;
        Font = new Font("Segoe UI", 10);
        Icon = CreateWindowIcon();
        FormClosing += OnClosing;

        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var settingsDir = Path.Combine(appData, "MANBO_CONTROL_DOTNET");
        Directory.CreateDirectory(settingsDir);
        _settingsPath = Path.Combine(settingsDir, "settings.json");

        _voiceButton = MakeButton("🎙  Слушать команду", Teal, Bg, StartVoice);

        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            BackColor = Bg,
            Padding = new Padding(20, 16, 20, 12),
            ColumnCount = 1,
            RowCount = 4
        };
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 88));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 94));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));
        Controls.Add(root);

        root.Controls.Add(BuildHeader(), 0, 0);
        root.Controls.Add(BuildConnectionCard(), 0, 1);

        _contentHost = new Panel { Dock = DockStyle.Fill, BackColor = Bg, Padding = new Padding(0, 2, 0, 2) };
        var grid = new TableLayoutPanel { Dock = DockStyle.Fill, BackColor = Bg, ColumnCount = 2, RowCount = 1 };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 65));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 35));
        _leftFlow = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false,
            AutoScroll = true, BackColor = Bg, Padding = new Padding(0, 0, 12, 8)
        };
        _rightFlow = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false,
            AutoScroll = true, BackColor = Bg, Padding = new Padding(4, 0, 0, 8)
        };
        grid.Controls.Add(_leftFlow, 0, 0);
        grid.Controls.Add(_rightFlow, 1, 0);
        _contentHost.Controls.Add(grid);
        root.Controls.Add(_contentHost, 0, 2);
        root.Controls.Add(BuildFooter(), 0, 3);

        BuildLeftCards();
        BuildRightCards();
        _contentHost.SizeChanged += (_, _) => ResizeCards();
        Shown += (_, _) => { ResizeCards(); RefreshPorts(); };

        _serialThread = new Thread(SerialLoop) { IsBackground = true, Name = "MANBO .NET Serial Worker" };
        _serialThread.Start();
        _portTimer.Tick += (_, _) => RefreshPorts();
        _portTimer.Start();
    }

    private Control BuildHeader()
    {
        var header = new Panel { Dock = DockStyle.Fill, BackColor = Bg };
        var logo = new Panel { Size = new Size(60, 60), Location = new Point(2, 5) };
        logo.Paint += (_, e) =>
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using var brush = new SolidBrush(Teal);
            e.Graphics.FillEllipse(brush, 1, 1, 58, 58);
            using var font = new Font("Segoe UI", 27, FontStyle.Bold);
            using var textBrush = new SolidBrush(Bg);
            var rect = new RectangleF(1, 2, 58, 56);
            using var format = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            e.Graphics.DrawString("M", font, textBrush, rect, format);
        };
        header.Controls.Add(logo);

        var title = new Label
        {
            Text = "MANBO", AutoSize = true, Location = new Point(78, 2),
            Font = new Font("Segoe UI", 28, FontStyle.Bold), ForeColor = TextMain
        };
        var subtitle = new Label
        {
            Text = "ПУЛЬТ УПРАВЛЕНИЯ РОБОТОМ", AutoSize = true, Location = new Point(82, 50),
            Font = new Font("Segoe UI", 9, FontStyle.Bold), ForeColor = Muted
        };
        var version = new Label
        {
            Text = "5.0  ·  .NET SERIAL", AutoSize = true,
            Font = new Font("Segoe UI", 11, FontStyle.Bold), ForeColor = Teal,
            Anchor = AnchorStyles.Top | AnchorStyles.Right
        };
        header.Controls.AddRange([title, subtitle, version]);
        header.Resize += (_, _) => version.Location = new Point(header.ClientSize.Width - version.Width - 8, 23);
        return header;
    }

    private Control BuildConnectionCard()
    {
        var card = new ManboCard { Dock = DockStyle.Fill, BackColor = Panel, Padding = new Padding(15, 10, 15, 10) };
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, BackColor = Color.Transparent, ColumnCount = 5, RowCount = 2 };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 145));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 112));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 164));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 172));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 22));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        var heading = MakeLabel("BLUETOOTH CONNECTION", 9, Teal, true);
        layout.Controls.Add(heading, 0, 0);
        layout.SetColumnSpan(heading, 5);
        _ports.Dock = DockStyle.Fill;
        _ports.FlatStyle = FlatStyle.Flat;
        _ports.BackColor = PanelAlt;
        _ports.ForeColor = TextMain;
        _ports.Font = new Font("Segoe UI", 10, FontStyle.Bold);
        _ports.Margin = new Padding(0, 2, 8, 0);
        layout.Controls.Add(_ports, 0, 1);

        var refresh = MakeButton("Обновить", PanelAlt, TextMain, RefreshPorts);
        refresh.Dock = DockStyle.Fill;
        refresh.Margin = new Padding(0, 2, 8, 0);
        layout.Controls.Add(refresh, 1, 1);

        var test = MakeButton("Проверить / ВСТАТЬ", Pink, TextMain, () => Enqueue(0x31, "Встать / проверить связь"));
        test.Dock = DockStyle.Fill;
        test.Margin = new Padding(0, 2, 8, 0);
        layout.Controls.Add(test, 2, 1);

        var settings = MakeButton("Bluetooth", PanelAlt, TextMain, () =>
        {
            try { Process.Start(new ProcessStartInfo("ms-settings:bluetooth") { UseShellExecute = true }); }
            catch { SetStatus("Не удалось открыть настройки Bluetooth", false); }
        });
        settings.Dock = DockStyle.Fill;
        settings.Margin = new Padding(0, 2, 8, 0);
        layout.Controls.Add(settings, 3, 1);

        _status.Dock = DockStyle.Fill;
        layout.Controls.Add(_status, 4, 1);
        card.Controls.Add(layout);
        return card;
    }

    private Control BuildFooter()
    {
        var footer = new Panel { Dock = DockStyle.Fill, BackColor = Bg };
        _last.Dock = DockStyle.Fill;
        footer.Controls.Add(_last);
        var protocol = MakeLabel("SPP  ·  9600  ·  8N1  ·  WINDOWS SERIALPORT", 8.5f, Muted, true);
        protocol.AutoSize = true;
        protocol.Anchor = AnchorStyles.Right | AnchorStyles.Top;
        footer.Controls.Add(protocol);
        footer.Resize += (_, _) => protocol.Location = new Point(footer.ClientSize.Width - protocol.Width - 4, 15);
        return footer;
    }

    private void BuildLeftCards()
    {
        var movement = CreateCard(_leftFlow, "ДВИЖЕНИЕ", "Удерживай направление. Отпусти — робот выполнит команду «Встать».", 356);
        var pad = new TableLayoutPanel
        {
            Location = new Point(14, 66), Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
            Height = 258, ColumnCount = 3, RowCount = 3, BackColor = Panel
        };
        for (int i = 0; i < 3; i++) pad.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.333f));
        for (int i = 0; i < 3; i++) pad.RowStyles.Add(new RowStyle(SizeType.Percent, 33.333f));
        pad.Controls.Add(HoldButton("▲\nВПЕРЁД", 0x33, "Вперёд", Blue), 1, 0);
        pad.Controls.Add(HoldButton("◀  НАЛЕВО", 0x35, "Поворот влево", Lilac), 0, 1);
        var stopButton = MakeButton("СТОП\nВСТАТЬ", Pink, TextMain, () => Enqueue(0x31, "Стоп / встать"));
        stopButton.Dock = DockStyle.Fill;
        pad.Controls.Add(stopButton, 1, 1);
        pad.Controls.Add(HoldButton("НАПРАВО  ▶", 0x36, "Поворот вправо", Lilac), 2, 1);
        pad.Controls.Add(HoldButton("▼\nНАЗАД", 0x34, "Назад", Blue), 1, 2);
        movement.Controls.Add(pad);

        var poses = CreateCard(_leftFlow, "ПОЗЫ", "Основные положения робота.", 166);
        AddTwoColumnButtons(poses, 66, [
            ("Расслабиться", 0x29, PanelAlt), ("Сесть", 0x30, PanelAlt),
            ("Встать", 0x31, PanelAlt), ("Лечь", 0x32, PanelAlt)
        ]);

        var voice = CreateCard(_leftFlow, "ГОЛОСОВОЕ УПРАВЛЕНИЕ", "Команды на русском языке через микрофон компьютера.", 146);
        _voiceStatus.Location = new Point(16, 62);
        _voiceStatus.Size = new Size(500, 22);
        voice.Controls.Add(_voiceStatus);
        _voiceButton.Location = new Point(16, 88);
        _voiceButton.Size = new Size(240, 42);
        voice.Controls.Add(_voiceButton);
    }

    private void BuildRightCards()
    {
        var actions = CreateCard(_rightFlow, "ИГРАЕМ", "Трюки и поведение.", 378);
        int y = 65;
        foreach (var item in new (string Label, byte Code, Color Fill)[] {
            ("👋  Приветствие", 0x43, Green), ("🐾  Хвост", 0x40, Yellow),
            ("🎉  Прыжок вперёд", 0x41, Pink), ("↩  Прыжок назад", 0x42, Lilac),
            ("〰  Покачивание", 0x37, PanelAlt), ("Быстрее движение", 0x38, PanelAlt),
            ("Быстрее покачивание", 0x39, PanelAlt)
        })
        {
            var button = MakeButton(item.Label, item.Fill, TextMain, () => Enqueue(item.Code, item.Label));
            button.Location = new Point(14, y);
            button.Size = new Size(260, 39);
            button.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            actions.Controls.Add(button);
            y += 43;
        }

        var lighting = CreateCard(_rightFlow, "ПОДСВЕТКА", "LED и эффект дыхания.", 226);
        int ly = 65;
        foreach (var item in new (string Label, byte Code, Color Fill)[] {
            ("Свет ВКЛ", 0x44, Yellow), ("Свет ВЫКЛ", 0x45, PanelAlt),
            ("Дыхание LED ВКЛ", 0x46, Green), ("Дыхание LED ВЫКЛ", 0x47, PanelAlt)
        })
        {
            var button = MakeButton(item.Label, item.Fill, TextMain, () => Enqueue(item.Code, item.Label));
            button.Location = new Point(14, ly);
            button.Size = new Size(260, 34);
            button.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            lighting.Controls.Add(button);
            ly += 37;
        }

        var info = CreateCard(_rightFlow, "СВЯЗЬ", "Bluetooth Classic SPP · 9600 бод · 8N1.", 100);
        var infoText = MakeLabel("Подключай только один пульт одновременно: Windows или Android.", 9, Muted, false);
        infoText.Location = new Point(15, 62);
        infoText.Size = new Size(260, 34);
        infoText.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
        info.Controls.Add(infoText);
    }

    private ManboCard CreateCard(FlowLayoutPanel parent, string title, string subtitle, int height)
    {
        var card = new ManboCard { Height = height, Width = 500, Margin = new Padding(0, 0, 0, 12), BackColor = Panel, Padding = new Padding(0) };
        card.Controls.Add(MakeLabel(title, 11, Teal, true, new Point(15, 12)));
        card.Controls.Add(MakeLabel(subtitle, 8.5f, Muted, false, new Point(15, 36)));
        parent.Controls.Add(card);
        return card;
    }

    private void ResizeCards()
    {
        if (_contentHost.ClientSize.Width < 10) return;
        int usable = _contentHost.ClientSize.Width;
        int leftWidth = (int)(usable * 0.65) - 14;
        int rightWidth = usable - leftWidth - 16;
        foreach (Control c in _leftFlow.Controls) c.Width = Math.Max(420, leftWidth);
        foreach (Control c in _rightFlow.Controls) c.Width = Math.Max(260, rightWidth);
    }

    private void AddTwoColumnButtons(Panel parent, int top, (string Label, byte Code, Color Fill)[] items)
    {
        int gap = 8;
        for (int i = 0; i < items.Length; i++)
        {
            int index = i;
            int col = i % 2;
            int row = i / 2;
            var button = MakeButton(items[index].Label, items[index].Fill, TextMain,
                () => Enqueue(items[index].Code, items[index].Label));
            int width = (parent.Width - 42) / 2;
            button.Location = new Point(14 + col * (width + gap), top + row * 42);
            button.Size = new Size(width, 36);
            parent.Controls.Add(button);
            parent.SizeChanged += (_, _) =>
            {
                int w = (parent.Width - 42) / 2;
                button.Location = new Point(14 + col * (w + gap), top + row * 42);
                button.Size = new Size(w, 36);
            };
        }
    }

    private static Label MakeLabel(string value, float size, Color color, bool bold, Point? location = null)
    {
        return new Label
        {
            Text = value,
            AutoSize = location is null,
            Location = location ?? Point.Empty,
            ForeColor = color,
            BackColor = Color.Transparent,
            Font = new Font("Segoe UI", size, bold ? FontStyle.Bold : FontStyle.Regular)
        };
    }

    private ManboButton MakeButton(string text, Color fill, Color foreground, Action action)
    {
        var button = new ManboButton
        {
            Text = text,
            FillColor = fill,
            ForeColor = foreground,
            Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
            Cursor = Cursors.Hand,
            Size = new Size(150, 42),
            Margin = new Padding(4),
            UseVisualStyleBackColor = false
        };
        button.Click += (_, _) => action();
        return button;
    }

    private ManboButton HoldButton(string text, byte code, string label, Color fill)
    {
        var button = MakeButton(text, fill, TextMain, () => { });
        button.Dock = DockStyle.Fill;
        button.Font = new Font("Segoe UI", 10, FontStyle.Bold);
        button.MouseDown += (_, e) =>
        {
            if (e.Button == MouseButtons.Left) Enqueue(code, label);
        };
        button.MouseUp += (_, e) =>
        {
            if (e.Button == MouseButtons.Left) Enqueue(0x31, "Отпускание движения / встать");
        };
        button.MouseCaptureChanged += (_, _) =>
        {
            if (!button.Capture && (Control.MouseButtons & MouseButtons.Left) == 0 && button.Tag as string == "held")
            {
                button.Tag = null;
                Enqueue(0x31, "Отпускание движения / встать");
            }
        };
        button.MouseDown += (_, _) => button.Tag = "held";
        button.MouseUp += (_, _) => button.Tag = null;
        return button;
    }

    private void RefreshPorts()
    {
        if (Interlocked.Exchange(ref _portScanBusy, 1) == 1) return;
        _ = Task.Run(() =>
        {
            string[] names;
            try { names = SerialPort.GetPortNames().OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToArray(); }
            catch (Exception ex)
            {
                Ui(() => SetStatus("Ошибка списка COM: " + ex.Message, false));
                Interlocked.Exchange(ref _portScanBusy, 0);
                return;
            }
            Interlocked.Exchange(ref _portScanBusy, 0);
            if (IsDisposed || _closing) return;
            Ui(() =>
            {
                string selected = _ports.SelectedItem?.ToString() ?? LoadLastPort() ?? "COM3";
                _ports.BeginUpdate();
                _ports.Items.Clear();
                _ports.Items.AddRange(names);
                _ports.EndUpdate();
                if (_ports.Items.Contains(selected)) _ports.SelectedItem = selected;
                else if (_ports.Items.Contains("COM3")) _ports.SelectedItem = "COM3";
                else if (_ports.Items.Count > 0) _ports.SelectedIndex = 0;
                SaveLastPort(_ports.SelectedItem?.ToString());
                SetStatus(_ports.SelectedItem is string port ? $"{port} найден · готов к отправке команд" : "Bluetooth COM-порт не найден", false);
            });
        });
    }

    private void Enqueue(byte code, string label)
    {
        var port = _ports.SelectedItem?.ToString();
        if (string.IsNullOrWhiteSpace(port))
        {
            SetStatus("Сначала выбери COM-порт", false);
            return;
        }
        SaveLastPort(port);
        if (_closing || _queue.IsAddingCompleted) return;
        try
        {
            _queue.Add(new CommandItem(port, code, label));
            _last.Text = $"В очереди: {label} · 0x{code:X2}";
        }
        catch (InvalidOperationException) { }
    }

    private void SerialLoop()
    {
        foreach (var item in _queue.GetConsumingEnumerable())
        {
            var sw = Stopwatch.StartNew();
            try
            {
                // Same tested transport as the PowerShell CMD test:
                // open COM -> send a single byte -> close COM.
                using (var port = new SerialPort(item.Port, 9600, Parity.None, 8, StopBits.One))
                {
                    port.WriteTimeout = 1000;
                    port.Open();
                    byte[] payload = [item.Code];
                    port.Write(payload, 0, 1);
                    port.Close();
                }
                sw.Stop();
                Ui(() =>
                {
                    _last.Text = $"Отправлено: {item.Label} · 0x{item.Code:X2} · {sw.ElapsedMilliseconds} мс";
                    SetStatus($"{item.Port}: команда отправлена", true);
                });
            }
            catch (Exception ex)
            {
                sw.Stop();
                string why = ex.Message;
                if (why.Contains("Access is denied", StringComparison.OrdinalIgnoreCase))
                    why = "COM занят другой программой. Закрой Android-пульт и другие терминалы.";
                else if (why.Contains("FileNotFound", StringComparison.OrdinalIgnoreCase) ||
                         why.Contains("The system cannot find the file", StringComparison.OrdinalIgnoreCase))
                    why = "COM-порт исчез. Проверь сопряжение JDY-31.";
                Ui(() => SetStatus($"{item.Port}: {why}", false));
            }
        }
    }

    private void Ui(Action action)
    {
        if (IsDisposed || _closing) return;
        try { BeginInvoke(action); } catch (InvalidOperationException) { }
    }

    private void SetStatus(string message, bool good)
    {
        _status.Text = "●  " + message;
        _status.ForeColor = good ? Teal : Muted;
    }

    private void SaveLastPort(string? port)
    {
        if (string.IsNullOrWhiteSpace(port)) return;
        try { File.WriteAllText(_settingsPath, JsonSerializer.Serialize(new SettingsModel(port))); } catch { }
    }

    private string? LoadLastPort()
    {
        try { return JsonSerializer.Deserialize<SettingsModel>(File.ReadAllText(_settingsPath))?.LastPort; }
        catch { return null; }
    }

    private void StartVoice()
    {
        try
        {
            if (_speech is not null)
            {
                _speech.RecognizeAsyncCancel();
                _speech.Dispose();
                _speech = null;
                _voiceButton.Text = "🎙  Слушать команду";
                _voiceStatus.Text = "Голосовое управление остановлено";
                return;
            }
            var ru = SpeechRecognitionEngine.InstalledRecognizers()
                .FirstOrDefault(x => x.Culture.Name.Equals("ru-RU", StringComparison.OrdinalIgnoreCase));
            if (ru is null)
            {
                _voiceStatus.Text = "В Windows не установлен русский речевой пакет ru-RU";
                return;
            }
            _speech = new SpeechRecognitionEngine(ru);
            var choices = new Choices(
                "встань", "стой", "стоп", "вперёд", "вперед", "назад", "налево", "влево",
                "направо", "вправо", "сядь", "сесть", "ляг", "лечь", "привет", "поздоровайся",
                "хвост", "помаши хвостом", "прыжок", "прыгни", "покачивайся", "качайся",
                "включи свет", "свет включи", "выключи свет", "свет выключи");
            var grammar = new Grammar(new GrammarBuilder(choices) { Culture = ru.Culture });
            _speech.LoadGrammar(grammar);
            _speech.SetInputToDefaultAudioDevice();
            _speech.SpeechRecognized += (_, e) =>
            {
                if (e.Result.Confidence < 0.55f) return;
                var phrase = e.Result.Text.ToLowerInvariant();
                var command = ResolveVoice(phrase);
                if (command is { } c) Ui(() => Enqueue(c.Code, $"Голос: {phrase}"));
            };
            _speech.RecognizeCompleted += (_, _) => Ui(() => { _voiceButton.Text = "🎙  Слушать команду"; });
            _speech.RecognizeAsync(RecognizeMode.Multiple);
            _voiceButton.Text = "Остановить голос";
            _voiceStatus.Text = "Слушаю команды на русском языке";
        }
        catch (Exception ex) { _voiceStatus.Text = "Голосовое управление недоступно: " + ex.Message; }
    }

    private static (byte Code, string Label)? ResolveVoice(string phrase)
    {
        if (phrase is "встань" or "стой" or "стоп") return (0x31, "Встать / стоп");
        if (phrase is "вперёд" or "вперед") return (0x33, "Вперёд");
        if (phrase == "назад") return (0x34, "Назад");
        if (phrase is "налево" or "влево") return (0x35, "Поворот влево");
        if (phrase is "направо" or "вправо") return (0x36, "Поворот вправо");
        if (phrase is "сядь" or "сесть") return (0x30, "Сесть");
        if (phrase is "ляг" or "лечь") return (0x32, "Лечь");
        if (phrase is "привет" or "поздоровайся") return (0x43, "Приветствие");
        if (phrase is "хвост" or "помаши хвостом") return (0x40, "Хвост");
        if (phrase is "прыжок" or "прыгни") return (0x41, "Прыжок вперёд");
        if (phrase is "покачивайся" or "качайся") return (0x37, "Покачивание");
        if (phrase is "включи свет" or "свет включи") return (0x44, "Свет включить");
        if (phrase is "выключи свет" or "свет выключи") return (0x45, "Свет выключить");
        return null;
    }

    private void OnClosing(object? sender, FormClosingEventArgs e)
    {
        _closing = true;
        _portTimer.Stop();
        try { _speech?.RecognizeAsyncCancel(); _speech?.Dispose(); } catch { }
        _queue.CompleteAdding();
        _serialThread.Join(1500);
        _queue.Dispose();
    }

    private Icon CreateWindowIcon()
    {
        using var bitmap = new Bitmap(64, 64);
        using (var graphics = Graphics.FromImage(bitmap))
        {
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            graphics.Clear(Bg);
            using var brush = new SolidBrush(Teal);
            graphics.FillEllipse(brush, 3, 3, 58, 58);
            using var font = new Font("Segoe UI", 34, FontStyle.Bold, GraphicsUnit.Pixel);
            using var textBrush = new SolidBrush(Bg);
            using var format = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            graphics.DrawString("M", font, textBrush, new RectangleF(3, 1, 58, 60), format);
        }
        IntPtr handle = bitmap.GetHicon();
        try { return (Icon)Icon.FromHandle(handle).Clone(); }
        finally { DestroyIcon(handle); }
    }
}

internal sealed class ManboCard : Panel
{
    public ManboCard()
    {
        DoubleBuffered = true;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using var path = Rounded(ClientRectangle, 18);
        using var brush = new SolidBrush(BackColor);
        using var pen = new Pen(Color.FromArgb(39, 72, 94), 1);
        e.Graphics.FillPath(brush, path);
        e.Graphics.DrawPath(pen, path);
        base.OnPaint(e);
    }

    private static GraphicsPath Rounded(Rectangle bounds, int radius)
    {
        int d = radius * 2;
        var path = new GraphicsPath();
        path.AddArc(bounds.Left, bounds.Top, d, d, 180, 90);
        path.AddArc(bounds.Right - d - 1, bounds.Top, d, d, 270, 90);
        path.AddArc(bounds.Right - d - 1, bounds.Bottom - d - 1, d, d, 0, 90);
        path.AddArc(bounds.Left, bounds.Bottom - d - 1, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }
}

internal sealed class ManboButton : Button
{
    public Color FillColor { get; set; } = Color.FromArgb(22, 48, 70);
    private bool _hover;
    private bool _pressed;

    public ManboButton()
    {
        FlatStyle = FlatStyle.Flat;
        FlatAppearance.BorderSize = 0;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
    }

    protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = false; _pressed = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseDown(MouseEventArgs e) { _pressed = true; Invalidate(); base.OnMouseDown(e); }
    protected override void OnMouseUp(MouseEventArgs e) { _pressed = false; Invalidate(); base.OnMouseUp(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        var fill = FillColor;
        if (_pressed) fill = ControlPaint.Dark(fill, 0.12f);
        else if (_hover) fill = ControlPaint.Light(fill, 0.08f);
        var rect = new Rectangle(0, 0, Width - 1, Height - 1);
        using var path = new GraphicsPath();
        int radius = Math.Min(15, Math.Max(7, Height / 5));
        int d = radius * 2;
        path.AddArc(rect.Left, rect.Top, d, d, 180, 90);
        path.AddArc(rect.Right - d, rect.Top, d, d, 270, 90);
        path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
        path.AddArc(rect.Left, rect.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        using var brush = new SolidBrush(fill);
        using var pen = new Pen(Color.FromArgb(45, 82, 105), 1);
        e.Graphics.FillPath(brush, path);
        e.Graphics.DrawPath(pen, path);
        TextRenderer.DrawText(e.Graphics, Text, Font, new Rectangle(7, 4, Width - 14, Height - 8),
            Enabled ? ForeColor : Color.FromArgb(120, ForeColor),
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
            TextFormatFlags.WordBreak | TextFormatFlags.EndEllipsis);
    }
}
