using System;
using System.Collections.Concurrent;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Diagnostics;
using System.Drawing;
using System.IO.Ports;
using System.Speech.Recognition;
using System.Text.Json;

namespace ManboControl;

public sealed class MainForm : Form
{
    private static readonly Color Bg = Color.FromArgb(248, 245, 237);
    private static readonly Color Ink = Color.FromArgb(38, 49, 70);
    private static readonly Color Muted = Color.FromArgb(112, 125, 146);
    private static readonly Color Blue = Color.FromArgb(216, 235, 250);
    private static readonly Color Lilac = Color.FromArgb(233, 226, 247);
    private static readonly Color Mint = Color.FromArgb(222, 242, 231);
    private static readonly Color Yellow = Color.FromArgb(255, 243, 205);
    private static readonly Color Pink = Color.FromArgb(249, 222, 228);

    private readonly BlockingCollection<CommandItem> _queue = new();
    private readonly Thread _serialThread;
    private readonly System.Windows.Forms.Timer _portTimer = new() { Interval = 3000 };
    private readonly string _settingsPath;
    private readonly ComboBox _ports = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 125 };
    private readonly Label _status = new() { AutoSize = true, ForeColor = Muted, Font = new Font("Segoe UI", 10, FontStyle.Bold) };
    private readonly Label _last = new() { AutoSize = true, ForeColor = Muted };
    private readonly Label _voiceStatus = new() { AutoSize = true, ForeColor = Muted };
    private readonly Button _voiceButton;
    private SpeechRecognitionEngine? _speech;
    private volatile bool _closing;
    private int _portScanBusy;

    private record CommandItem(string Port, byte Code, string Label);
    private sealed record SettingsModel(string? LastPort);

    public MainForm()
    {
        Text = "MANBO CONTROL 4.0  |  Робот-пёс";
        StartPosition = FormStartPosition.CenterScreen;
        MinimumSize = new Size(930, 650);
        Size = new Size(1180, 790);
        BackColor = Bg;
        ForeColor = Ink;
        Font = new Font("Segoe UI", 10);
        FormClosing += OnClosing;

        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var settingsDir = Path.Combine(appData, "MANBO_CONTROL_DOTNET");
        Directory.CreateDirectory(settingsDir);
        _settingsPath = Path.Combine(settingsDir, "settings.json");

        _voiceButton = CreateButton("🎙 Слушать команду", Mint, StartVoice);
        BuildLayout();

        _serialThread = new Thread(SerialLoop) { IsBackground = true, Name = "MANBO .NET Serial Worker" };
        _serialThread.Start();
        Shown += (_, _) => RefreshPorts();
        _portTimer.Tick += (_, _) => RefreshPorts();
        _portTimer.Start();
    }

    private void BuildLayout()
    {
        var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, Padding = new Padding(18), BackColor = Bg };
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 88));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 54));
        Controls.Add(root);

        var header = new Panel { Dock = DockStyle.Fill, BackColor = Bg };
        var mascot = new Label { Text = "🐶", Font = new Font("Segoe UI Emoji", 39), AutoSize = true, Location = new Point(4, 4) };
        var title = new Label { Text = "MANBO", Font = new Font("Segoe UI", 27, FontStyle.Bold), ForeColor = Ink, AutoSize = true, Location = new Point(88, 5) };
        var subtitle = new Label { Text = "МАЛЕНЬКИЙ ПЁС · БОЛЬШОЕ УПРАВЛЕНИЕ", Font = new Font("Segoe UI", 9, FontStyle.Bold), ForeColor = Muted, AutoSize = true, Location = new Point(92, 52) };
        var version = new Label { Text = "4.0  ·  .NET SERIAL", Font = new Font("Segoe UI", 12, FontStyle.Bold), ForeColor = Color.FromArgb(76, 145, 201), AutoSize = true, Anchor = AnchorStyles.Top | AnchorStyles.Right };
        header.Controls.AddRange([mascot, title, subtitle, version]);
        header.Resize += (_, _) => version.Location = new Point(header.ClientSize.Width - version.Width - 18, 28);
        root.Controls.Add(header, 0, 0);

        var main = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, BackColor = Bg };
        main.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 74));
        main.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 26));
        root.Controls.Add(main, 0, 1);

        var left = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true, BackColor = Bg, Padding = new Padding(0, 0, 12, 0) };
        var right = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true, BackColor = Bg };
        main.Controls.Add(left, 0, 0);
        main.Controls.Add(right, 1, 0);

        var connection = Card(LeftWidth, 95);
        AddHeader(connection, "BLUETOOTH", "Windows .NET SerialPort · одна короткая COM-сессия на команду");
        _ports.Location = new Point(16, 49);
        _ports.Font = new Font("Segoe UI", 10, FontStyle.Bold);
        connection.Controls.Add(_ports);
        var refresh = CreateButton("Обновить", Color.FromArgb(239, 243, 248), () => RefreshPorts());
        refresh.Location = new Point(150, 47); refresh.Size = new Size(105, 36); connection.Controls.Add(refresh);
        var check = CreateButton("Проверить / ВСТАТЬ", Pink, () => Enqueue(0x31, "Встать / проверить связь"));
        check.Location = new Point(264, 47); check.Size = new Size(172, 36); connection.Controls.Add(check);
        _status.Location = new Point(455, 57); connection.Controls.Add(_status);
        left.Controls.Add(connection);

        var movement = Card(LeftWidth, 330);
        AddHeader(movement, "ПОЕХАЛИ!", "Удерживай направление — отпускание отправляет команду «Встать»");
        var pad = new TableLayoutPanel { Location = new Point(0, 74), Size = new Size(LeftWidth, 220), ColumnCount = 3, RowCount = 3, BackColor = Color.White };
        for (int c = 0; c < 3; c++) pad.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.33f));
        for (int r = 0; r < 3; r++) pad.RowStyles.Add(new RowStyle(SizeType.Percent, 33.33f));
        pad.Controls.Add(HoldButton("▲\nВПЕРЁД", 0x33, "Вперёд", Blue), 1, 0);
        pad.Controls.Add(HoldButton("◀  ВЛЕВО", 0x35, "Поворот влево", Lilac), 0, 1);
        pad.Controls.Add(CreateButton("СТОП\nВСТАТЬ", Pink, () => Enqueue(0x31, "Встать / стоп")), 1, 1);
        pad.Controls.Add(HoldButton("ВПРАВО  ▶", 0x36, "Поворот вправо", Lilac), 2, 1);
        pad.Controls.Add(HoldButton("▼\nНАЗАД", 0x34, "Назад", Blue), 1, 2);
        movement.Controls.Add(pad);
        left.Controls.Add(movement);

        var poses = Card(LeftWidth, 135); AddHeader(poses, "ПОЗЫ", "Положения робота");
        AddGridButtons(poses, 2, [ ("Расслабиться", 0x29), ("Сесть", 0x30), ("Встать", 0x31), ("Лечь", 0x32) ], new Point(12, 62), LeftWidth - 24);
        left.Controls.Add(poses);

        var actions = Card(LeftWidth, 148); AddHeader(actions, "ГОЛОСОВОЕ УПРАВЛЕНИЕ", "Использует установленный в Windows русский речевой движок");
        _voiceStatus.Location = new Point(16, 65); actions.Controls.Add(_voiceStatus);
        _voiceButton.Location = new Point(16, 91); _voiceButton.Size = new Size(220, 42); actions.Controls.Add(_voiceButton);
        left.Controls.Add(actions);

        var play = Card(RightWidth, 360); AddHeader(play, "ИГРАЕМ", "Трюки и поведение");
        int y = 62;
        foreach (var item in new (string, int, Color)[] {
            ("👋 Приветствие", 0x43, Mint), ("🐾 Хвост", 0x40, Yellow), ("🎉 Прыжок вперёд", 0x41, Pink),
            ("↩ Прыжок назад", 0x42, Lilac), ("〰 Покачивание", 0x37, Color.FromArgb(223,241,245)),
            ("Быстрее движение", 0x38, Color.FromArgb(237,241,250)), ("Быстрее покачивание", 0x39, Color.FromArgb(237,241,250)) })
        {
            var b = CreateButton(item.Item1, item.Item3, () => Enqueue((byte)item.Item2, item.Item1));
            b.Location = new Point(12, y); b.Size = new Size(RightWidth - 24, 38); play.Controls.Add(b); y += 42;
        }
        right.Controls.Add(play);

        var lighting = Card(RightWidth, 173); AddHeader(lighting, "ПОДСВЕТКА", "LED и эффект дыхания");
        int ly = 62;
        foreach (var item in new (string, byte, Color)[] { ("Свет ВКЛ",0x44,Yellow), ("Свет ВЫКЛ",0x45,Color.FromArgb(241,243,246)), ("Дыхание LED ВКЛ",0x46,Mint), ("Дыхание LED ВЫКЛ",0x47,Color.FromArgb(241,243,246)) })
        {
            var b = CreateButton(item.Item1, item.Item3, () => Enqueue(item.Item2, item.Item1));
            b.Location = new Point(12, ly); b.Size = new Size(RightWidth - 24, 34); lighting.Controls.Add(b); ly += 36;
        }
        right.Controls.Add(lighting);

        var footer = new Panel { Dock = DockStyle.Fill, BackColor = Bg };
        _last.Location = new Point(5, 16); footer.Controls.Add(_last);
        var protocol = new Label { Text = "SPP · 9600 · 8N1 · .NET SerialPort", ForeColor = Muted, AutoSize = true, Anchor = AnchorStyles.Right | AnchorStyles.Top };
        footer.Controls.Add(protocol);
        footer.Resize += (_, _) => protocol.Location = new Point(footer.ClientSize.Width - protocol.Width - 8, 16);
        root.Controls.Add(footer, 0, 2);
    }

    private int LeftWidth => Math.Max(550, (int)(ClientSize.Width * 0.70));
    private int RightWidth => Math.Max(240, (int)(ClientSize.Width * 0.24));

    private static Panel Card(int width, int height) => new() { Width = width, Height = height, BackColor = Color.White, Margin = new Padding(0, 0, 0, 12), BorderStyle = BorderStyle.FixedSingle };

    private static void AddHeader(Control parent, string title, string subtitle)
    {
        var a = new Label { Text = title, Location = new Point(16, 12), AutoSize = true, Font = new Font("Segoe UI", 12, FontStyle.Bold), ForeColor = Ink };
        var b = new Label { Text = subtitle, Location = new Point(16, 36), AutoSize = true, Font = new Font("Segoe UI", 8.5f), ForeColor = Muted };
        parent.Controls.Add(a); parent.Controls.Add(b);
    }

    private static Button CreateButton(string text, Color color, Action action)
    {
        var b = new Button { Text = text, BackColor = color, ForeColor = Ink, FlatStyle = FlatStyle.Flat, Font = new Font("Segoe UI", 9.5f, FontStyle.Bold), Cursor = Cursors.Hand, Margin = new Padding(5), Size = new Size(150, 42), UseVisualStyleBackColor = false };
        b.FlatAppearance.BorderSize = 0;
        b.Click += (_, _) => action();
        return b;
    }

    private Button HoldButton(string text, byte code, string label, Color color)
    {
        var b = CreateButton(text, color, () => { });
        b.Dock = DockStyle.Fill;
        b.MouseDown += (_, e) => { if (e.Button == MouseButtons.Left) Enqueue(code, label); };
        b.MouseUp += (_, e) => { if (e.Button == MouseButtons.Left) Enqueue(0x31, "Встать / отпускание движения"); };
        b.MouseLeave += (_, _) => { if (b.Capture) Enqueue(0x31, "Встать / отпускание движения"); };
        return b;
    }

    private void AddGridButtons(Panel parent, int columns, (string Label, byte Code)[] items, Point start, int width)
    {
        int gap = 8, rows = (int)Math.Ceiling(items.Length / (double)columns), bw = (width - gap * (columns - 1)) / columns;
        for (int i = 0; i < items.Length; i++)
        {
            int index = i;
            var button = CreateButton(items[i].Label, Color.FromArgb(242, 245, 249), () => Enqueue(items[index].Code, items[index].Label));
            button.Location = new Point(start.X + (i % columns) * (bw + gap), start.Y + (i / columns) * 38);
            button.Size = new Size(bw, 34);
            parent.Controls.Add(button);
        }
    }

    private void RefreshPorts()
    {
        if (Interlocked.Exchange(ref _portScanBusy, 1) == 1) return;
        _ = Task.Run(() =>
        {
            string[] names;
            try { names = SerialPort.GetPortNames().OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToArray(); }
            catch (Exception ex) { Ui(() => SetStatus("Ошибка списка COM: " + ex.Message, false)); return; }
            finally { Interlocked.Exchange(ref _portScanBusy, 0); }
            if (IsDisposed || _closing) return;
            Ui(() =>
            {
                string selected = _ports.SelectedItem?.ToString() ?? LoadLastPort() ?? "COM3";
                _ports.BeginUpdate(); _ports.Items.Clear(); _ports.Items.AddRange(names); _ports.EndUpdate();
                if (_ports.Items.Contains(selected)) _ports.SelectedItem = selected;
                else if (_ports.Items.Count > 0) _ports.SelectedIndex = 0;
                SaveLastPort(_ports.SelectedItem?.ToString());
                SetStatus(_ports.SelectedItem is string port ? $"{port} найден в Windows · готов к командам" : "Bluetooth COM-порт не найден", false);
            });
        });
    }

    private void Enqueue(byte code, string label)
    {
        var port = _ports.SelectedItem?.ToString();
        if (string.IsNullOrWhiteSpace(port)) { SetStatus("Сначала выбери COM-порт", false); return; }
        SaveLastPort(port);
        if (_closing || _queue.IsAddingCompleted) return;
        _queue.Add(new CommandItem(port, code, label));
        _last.Text = $"В очереди: {label} · 0x{code:X2}";
    }

    private void SerialLoop()
    {
        foreach (var item in _queue.GetConsumingEnumerable())
        {
            var sw = Stopwatch.StartNew();
            try
            {
                // Exact behaviour proven by the user's PowerShell test:
                // open COM -> send one byte -> close COM. No persistent handle,
                // no polling and no pySerial flush/worker state.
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
                if (why.Contains("Access is denied", StringComparison.OrdinalIgnoreCase)) why = "COM занят другой программой. Закрой другой Bluetooth-пульт.";
                else if (why.Contains("FileNotFound", StringComparison.OrdinalIgnoreCase) || why.Contains("The system cannot find the file", StringComparison.OrdinalIgnoreCase)) why = "COM-порт исчез. Проверь сопряжение JDY-31.";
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
        _status.Text = message;
        _status.ForeColor = good ? Color.FromArgb(54, 139, 105) : Muted;
    }

    private void SaveLastPort(string? port)
    {
        if (string.IsNullOrWhiteSpace(port)) return;
        try { File.WriteAllText(_settingsPath, JsonSerializer.Serialize(new SettingsModel(port))); } catch { }
    }

    private string? LoadLastPort()
    {
        try { return JsonSerializer.Deserialize<SettingsModel>(File.ReadAllText(_settingsPath))?.LastPort; } catch { return null; }
    }

    private void StartVoice()
    {
        try
        {
            if (_speech is not null) { _speech.RecognizeAsyncCancel(); _speech.Dispose(); _speech = null; _voiceButton.Text = "🎙 Слушать команду"; _voiceStatus.Text = "Голосовое управление остановлено"; return; }
            var ru = SpeechRecognitionEngine.InstalledRecognizers().FirstOrDefault(x => x.Culture.Name.Equals("ru-RU", StringComparison.OrdinalIgnoreCase));
            if (ru is null) { _voiceStatus.Text = "В Windows не установлен русский речевой пакет ru-RU"; return; }
            _speech = new SpeechRecognitionEngine(ru);
            var choices = new Choices("встань", "стой", "стоп", "вперёд", "вперед", "назад", "налево", "влево", "направо", "вправо", "сядь", "сесть", "ляг", "лечь", "привет", "поздоровайся", "хвост", "помаши хвостом", "прыжок", "прыгни", "покачивайся", "качайся", "включи свет", "свет включи", "выключи свет", "свет выключи");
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
            _speech.RecognizeCompleted += (_, _) => Ui(() => { _voiceButton.Text = "🎙 Слушать команду"; });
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
}
