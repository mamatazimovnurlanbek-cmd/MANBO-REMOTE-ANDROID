package com.manbo.remote;

import android.Manifest;
import android.app.Activity;
import android.bluetooth.BluetoothAdapter;
import android.bluetooth.BluetoothDevice;
import android.bluetooth.BluetoothSocket;
import android.content.Intent;
import android.content.SharedPreferences;
import android.content.pm.PackageManager;
import android.graphics.Color;
import android.graphics.Typeface;
import android.graphics.drawable.GradientDrawable;
import android.os.Build;
import android.os.Bundle;
import android.provider.Settings;
import android.view.Gravity;
import android.view.MotionEvent;
import android.view.View;
import android.view.ViewGroup;
import android.widget.ArrayAdapter;
import android.widget.Button;
import android.widget.LinearLayout;
import android.widget.ScrollView;
import android.widget.Spinner;
import android.widget.TextView;
import android.widget.Toast;

import java.io.IOException;
import java.io.OutputStream;
import java.util.ArrayList;
import java.util.Collections;
import java.util.Comparator;
import java.util.Set;
import java.util.UUID;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;

public class MainActivity extends Activity {
    private static final int REQ_BT_CONNECT = 501;
    private static final int REQ_ENABLE_BT = 502;
    private static final UUID SPP_UUID = UUID.fromString("00001101-0000-1000-8000-00805F9B34FB");
    private static final String PREFS = "manbo_remote";
    private static final String PREF_DEVICE = "last_device";

    private static final int BG = Color.rgb(7, 19, 32);
    private static final int PANEL = Color.rgb(15, 35, 54);
    private static final int PANEL_ALT = Color.rgb(22, 48, 70);
    private static final int TEXT = Color.rgb(241, 247, 252);
    private static final int MUTED = Color.rgb(151, 174, 192);
    private static final int TEAL = Color.rgb(64, 224, 193);
    private static final int BLUE = Color.rgb(93, 164, 235);
    private static final int PINK = Color.rgb(247, 139, 157);
    private static final int YELLOW = Color.rgb(245, 201, 105);
    private static final int GREEN = Color.rgb(97, 211, 154);
    private static final int RED = Color.rgb(245, 112, 119);

    private BluetoothAdapter bluetoothAdapter;
    private BluetoothSocket socket;
    private OutputStream output;
    private final Object socketLock = new Object();
    private final ExecutorService commandQueue = Executors.newSingleThreadExecutor();
    private final ArrayList<BluetoothDevice> pairedDevices = new ArrayList<>();
    private Spinner deviceSpinner;
    private ArrayAdapter<String> spinnerAdapter;
    private TextView statusText;
    private TextView statusDot;
    private TextView lastCommand;
    private Button connectButton;
    private volatile boolean connecting = false;
    private SharedPreferences preferences;

    @Override
    protected void onCreate(Bundle savedInstanceState) {
        super.onCreate(savedInstanceState);
        getWindow().setStatusBarColor(BG);
        getWindow().setNavigationBarColor(BG);
        getWindow().getDecorView().setSystemUiVisibility(0);
        preferences = getSharedPreferences(PREFS, MODE_PRIVATE);
        bluetoothAdapter = BluetoothAdapter.getDefaultAdapter();
        buildUi();
        refreshPairedDevices();
    }

    private void buildUi() {
        ScrollView scroll = new ScrollView(this);
        scroll.setFillViewport(true);
        scroll.setBackgroundColor(BG);

        LinearLayout root = new LinearLayout(this);
        root.setOrientation(LinearLayout.VERTICAL);
        root.setPadding(dp(16), dp(16), dp(16), dp(26));
        scroll.addView(root);

        // Brand header
        LinearLayout header = new LinearLayout(this);
        header.setGravity(Gravity.CENTER_VERTICAL);
        header.setPadding(0, dp(4), 0, dp(12));

        TextView mark = text("M", 24, BG, true);
        mark.setGravity(Gravity.CENTER);
        mark.setBackground(round(TEAL, 17, Color.TRANSPARENT, 0));
        header.addView(mark, new LinearLayout.LayoutParams(dp(54), dp(54)));

        LinearLayout brand = new LinearLayout(this);
        brand.setOrientation(LinearLayout.VERTICAL);
        brand.setPadding(dp(12), 0, 0, 0);
        brand.addView(text("MANBO", 25, TEXT, true));
        brand.addView(text("ПУЛЬТ УПРАВЛЕНИЯ РОБОТОМ", 10, MUTED, true));
        header.addView(brand, new LinearLayout.LayoutParams(0, -2, 1));

        TextView version = text("2.0", 13, TEAL, true);
        version.setPadding(dp(12), dp(7), dp(12), dp(7));
        version.setBackground(round(PANEL_ALT, 18, Color.TRANSPARENT, 0));
        header.addView(version);
        root.addView(header);

        // Bluetooth card
        LinearLayout connection = card(root);
        addSectionTitle(connection, "BLUETOOTH", "Прямое подключение к JDY-31 SPP");
        deviceSpinner = new Spinner(this);
        deviceSpinner.setBackground(round(PANEL_ALT, 13, Color.rgb(54, 85, 108), 1));
        deviceSpinner.setPadding(dp(9), dp(5), dp(9), dp(5));
        connection.addView(deviceSpinner, new LinearLayout.LayoutParams(-1, dp(50)));
        addSpace(connection, 10);

        LinearLayout connectRow = new LinearLayout(this);
        connectRow.setOrientation(LinearLayout.HORIZONTAL);
        Button refresh = button("Обновить", PANEL_ALT, TEXT, 12);
        refresh.setOnClickListener(v -> refreshPairedDevices());
        connectRow.addView(refresh, new LinearLayout.LayoutParams(0, dp(46), 1));
        addSpaceHorizontal(connectRow, 8);

        Button settings = button("Настройки", PANEL_ALT, TEXT, 12);
        settings.setOnClickListener(v -> startActivity(new Intent(Settings.ACTION_BLUETOOTH_SETTINGS)));
        connectRow.addView(settings, new LinearLayout.LayoutParams(0, dp(46), 1));
        addSpaceHorizontal(connectRow, 8);

        connectButton = button("Подключить", TEAL, BG, 12);
        connectButton.setOnClickListener(v -> toggleConnection());
        connectRow.addView(connectButton, new LinearLayout.LayoutParams(0, dp(46), 1.25f));
        connection.addView(connectRow);
        addSpace(connection, 12);

        LinearLayout statusRow = new LinearLayout(this);
        statusRow.setGravity(Gravity.CENTER_VERTICAL);
        statusDot = text("●", 13, YELLOW, true);
        statusRow.addView(statusDot);
        statusText = text(" Поиск сопряжённых устройств…", 12, MUTED, true);
        statusText.setMaxLines(2);
        statusRow.addView(statusText, new LinearLayout.LayoutParams(0, -2, 1));
        connection.addView(statusRow);
        root.addView(connection);
        addSpace(root, 14);

        // Movement pad
        LinearLayout movement = card(root);
        addSectionTitle(movement, "ДВИЖЕНИЕ", "Удерживай направление. Отпусти — робот выполнит команду «Встать».");
        addCenteredMoveRow(movement, null, new MoveSpec("▲", "ВПЕРЁД", 0x33, BLUE));
        LinearLayout middle = new LinearLayout(this);
        middle.setGravity(Gravity.CENTER);
        middle.setOrientation(LinearLayout.HORIZONTAL);
        addMoveCell(middle, new MoveSpec("◀", "НАЛЕВО", 0x35, PANEL_ALT));
        Button stop = button("СТОП\nВСТАТЬ", PINK, BG, 12);
        LinearLayout.LayoutParams stopLp = new LinearLayout.LayoutParams(0, dp(78), 1.15f);
        stopLp.setMargins(dp(5), dp(4), dp(5), dp(4));
        middle.addView(stop, stopLp);
        stop.setOnClickListener(v -> sendCommand(0x31, "Стоп / встать"));
        addMoveCell(middle, new MoveSpec("▶", "НАПРАВО", 0x36, PANEL_ALT));
        movement.addView(middle);
        addCenteredMoveRow(movement, null, new MoveSpec("▼", "НАЗАД", 0x34, BLUE));
        root.addView(movement);
        addSpace(root, 14);

        // Poses
        LinearLayout poses = card(root);
        addSectionTitle(poses, "ПОЗЫ", "Основные положения");
        addActionGrid(poses, new String[]{"Встать", "Сесть", "Лечь", "Расслабиться"},
                new int[]{0x31, 0x30, 0x32, 0x29}, new int[]{BLUE, TEAL, PINK, PANEL_ALT});
        root.addView(poses);
        addSpace(root, 14);

        // Tricks
        LinearLayout actions = card(root);
        addSectionTitle(actions, "ТРЮКИ И ДЕЙСТВИЯ", "Команды робота");
        addActionGrid(actions,
                new String[]{"Приветствие", "Хвост", "Прыжок вперёд", "Прыжок назад", "Покачивание", "Быстрее движение", "Быстрее покачивание"},
                new int[]{0x43, 0x40, 0x41, 0x42, 0x37, 0x38, 0x39},
                new int[]{TEAL, YELLOW, PINK, PANEL_ALT, BLUE, PANEL_ALT, PANEL_ALT});
        root.addView(actions);
        addSpace(root, 14);

        // Lighting
        LinearLayout lights = card(root);
        addSectionTitle(lights, "ПОДСВЕТКА", "LED и эффект дыхания");
        addActionGrid(lights, new String[]{"Свет включить", "Свет выключить", "Дыхание LED ВКЛ", "Дыхание LED ВЫКЛ"},
                new int[]{0x44, 0x45, 0x46, 0x47}, new int[]{YELLOW, PANEL_ALT, TEAL, PANEL_ALT});
        root.addView(lights);
        addSpace(root, 14);

        LinearLayout voice = card(root);
        addSectionTitle(voice, "ГОЛОСОВОЙ МОДУЛЬ", "Голосовое управление робота");
        TextView note = text("Если в SU-03T1 загружена модель с командами, робот распознаёт их самостоятельно — телефон и интернет для этого не нужны.", 12, MUTED, false);
        note.setLineSpacing(dp(3), 1f);
        voice.addView(note);
        root.addView(voice);
        addSpace(root, 14);

        LinearLayout footer = card(root);
        footer.addView(text("СВЯЗЬ  ·  BLUETOOTH SPP  ·  9600 БОД", 10, TEAL, true));
        addSpace(footer, 7);
        lastCommand = text("Последняя команда: —", 11, MUTED, false);
        footer.addView(lastCommand);
        addSpace(footer, 6);
        TextView safety = text("Важно: отдельной команды аварийного STOP в исходном протоколе нет. Кнопка «Стоп / встать» отправляет 0x31.", 10, YELLOW, false);
        footer.addView(safety);

        setContentView(scroll);
    }

    private static final class MoveSpec {
        final String icon, label;
        final int code, color;
        MoveSpec(String icon, String label, int code, int color) {
            this.icon = icon; this.label = label; this.code = code; this.color = color;
        }
    }

    private void addCenteredMoveRow(LinearLayout parent, MoveSpec ignored, MoveSpec spec) {
        LinearLayout row = new LinearLayout(this);
        row.setGravity(Gravity.CENTER);
        addMoveCell(row, spec);
        parent.addView(row);
    }

    private void addMoveCell(LinearLayout row, MoveSpec spec) {
        LinearLayout cell = new LinearLayout(this);
        cell.setGravity(Gravity.CENTER);
        cell.setOrientation(LinearLayout.VERTICAL);
        Button b = button(spec.icon, spec.color, TEXT, 23);
        b.setOnTouchListener((v, event) -> {
            if (event.getAction() == MotionEvent.ACTION_DOWN) {
                sendCommand(spec.code, spec.label);
                v.setAlpha(0.72f);
                return true;
            }
            if (event.getAction() == MotionEvent.ACTION_UP || event.getAction() == MotionEvent.ACTION_CANCEL) {
                sendCommand(0x31, "Отпускание движения / встать");
                v.setAlpha(1f);
                return true;
            }
            return true;
        });
        cell.addView(b, new LinearLayout.LayoutParams(dp(78), dp(62)));
        TextView caption = text(spec.label, 9, MUTED, true);
        caption.setGravity(Gravity.CENTER);
        cell.addView(caption, new LinearLayout.LayoutParams(-1, dp(22)));
        LinearLayout.LayoutParams cellLp = new LinearLayout.LayoutParams(0, -2, 1);
        cellLp.setMargins(dp(3), dp(3), dp(3), dp(3));
        row.addView(cell, cellLp);
    }

    private void addActionGrid(LinearLayout parent, String[] labels, int[] codes, int[] colors) {
        for (int i = 0; i < labels.length; i += 2) {
            LinearLayout row = new LinearLayout(this);
            row.setOrientation(LinearLayout.HORIZONTAL);
            final int index = i;
            Button left = button(labels[index], colors[index], TEXT, 12);
            left.setOnClickListener(v -> sendCommand(codes[index], labels[index]));
            row.addView(left, new LinearLayout.LayoutParams(0, dp(48), 1));
            addSpaceHorizontal(row, 8);
            if (i + 1 < labels.length) {
                final int j = i + 1;
                Button right = button(labels[j], colors[j], TEXT, 12);
                right.setOnClickListener(v -> sendCommand(codes[j], labels[j]));
                row.addView(right, new LinearLayout.LayoutParams(0, dp(48), 1));
            } else {
                View spacer = new View(this);
                row.addView(spacer, new LinearLayout.LayoutParams(0, dp(48), 1));
            }
            parent.addView(row);
            if (i + 2 < labels.length) addSpace(parent, 7);
        }
    }

    private LinearLayout card(LinearLayout parent) {
        LinearLayout box = new LinearLayout(this);
        box.setOrientation(LinearLayout.VERTICAL);
        box.setPadding(dp(14), dp(14), dp(14), dp(14));
        box.setBackground(round(PANEL, 20, Color.rgb(35, 67, 91), 1));
        box.setElevation(dp(2));
        parent.addView(box, new LinearLayout.LayoutParams(-1, -2));
        return box;
    }

    private void addSectionTitle(LinearLayout parent, String title, String subtitle) {
        parent.addView(text(title, 11, TEAL, true));
        TextView sub = text(subtitle, 12, MUTED, false);
        sub.setPadding(0, dp(5), 0, dp(12));
        parent.addView(sub);
    }

    private Button button(String label, int background, int foreground, float size) {
        Button b = new Button(this);
        b.setText(label);
        b.setAllCaps(false);
        b.setGravity(Gravity.CENTER);
        b.setTextColor(foreground);
        b.setTextSize(size);
        b.setTypeface(Typeface.DEFAULT, Typeface.BOLD);
        b.setPadding(dp(6), dp(4), dp(6), dp(4));
        b.setMinHeight(0);
        b.setMinimumHeight(0);
        b.setBackground(round(background, 14, Color.TRANSPARENT, 0));
        return b;
    }

    private TextView text(String value, float size, int color, boolean bold) {
        TextView t = new TextView(this);
        t.setText(value);
        t.setTextSize(size);
        t.setTextColor(color);
        if (bold) t.setTypeface(Typeface.DEFAULT, Typeface.BOLD);
        return t;
    }

    private GradientDrawable round(int color, int radius, int stroke, int strokeWidth) {
        GradientDrawable d = new GradientDrawable();
        d.setColor(color);
        d.setCornerRadius(dp(radius));
        if (strokeWidth > 0) d.setStroke(dp(strokeWidth), stroke);
        return d;
    }

    private int dp(int value) {
        return Math.round(value * getResources().getDisplayMetrics().density);
    }

    private void addSpace(LinearLayout parent, int height) {
        View v = new View(this);
        parent.addView(v, new LinearLayout.LayoutParams(1, dp(height)));
    }

    private void addSpaceHorizontal(LinearLayout parent, int width) {
        View v = new View(this);
        parent.addView(v, new LinearLayout.LayoutParams(dp(width), 1));
    }

    private boolean hasBluetoothPermission() {
        return Build.VERSION.SDK_INT < 31 ||
                checkSelfPermission(Manifest.permission.BLUETOOTH_CONNECT) == PackageManager.PERMISSION_GRANTED;
    }

    private void requestBluetoothPermission() {
        if (Build.VERSION.SDK_INT >= 31) {
            requestPermissions(new String[]{Manifest.permission.BLUETOOTH_CONNECT}, REQ_BT_CONNECT);
        }
    }

    private void refreshPairedDevices() {
        if (bluetoothAdapter == null) {
            setStatus("На телефоне нет Bluetooth", false);
            return;
        }
        if (!hasBluetoothPermission()) {
            requestBluetoothPermission();
            return;
        }
        try {
            if (!bluetoothAdapter.isEnabled()) {
                setStatus("Включи Bluetooth телефона", false);
                startActivityForResult(new Intent(BluetoothAdapter.ACTION_REQUEST_ENABLE), REQ_ENABLE_BT);
                return;
            }

            pairedDevices.clear();
            ArrayList<String> display = new ArrayList<>();
            Set<BluetoothDevice> bonded = bluetoothAdapter.getBondedDevices();
            ArrayList<BluetoothDevice> devices = new ArrayList<>(bonded);
            Collections.sort(devices, Comparator.comparing(d -> {
                try { return d.getName() == null ? "" : d.getName(); }
                catch (SecurityException e) { return ""; }
            }, String.CASE_INSENSITIVE_ORDER));

            String last = preferences.getString(PREF_DEVICE, "");
            int preferredIndex = -1;
            for (BluetoothDevice device : devices) {
                String name = device.getName();
                if (name == null || name.trim().isEmpty()) name = "Bluetooth устройство";
                pairedDevices.add(device);
                display.add(name + "  ·  " + device.getAddress());
                if (device.getAddress().equals(last)) preferredIndex = pairedDevices.size() - 1;
                else if (preferredIndex < 0 && name.toUpperCase().contains("JDY-31")) preferredIndex = pairedDevices.size() - 1;
            }

            if (display.isEmpty()) display.add("Нет сопряжённых устройств");
            spinnerAdapter = new ArrayAdapter<String>(this, android.R.layout.simple_spinner_item, display) {
                @Override public View getView(int position, View convertView, ViewGroup parent) {
                    TextView view = (TextView) super.getView(position, convertView, parent);
                    view.setTextColor(TEXT); view.setTextSize(13); return view;
                }
                @Override public View getDropDownView(int position, View convertView, ViewGroup parent) {
                    TextView view = (TextView) super.getDropDownView(position, convertView, parent);
                    view.setTextColor(TEXT); view.setTextSize(13); view.setBackgroundColor(PANEL_ALT);
                    view.setPadding(dp(12), dp(13), dp(12), dp(13)); return view;
                }
            };
            spinnerAdapter.setDropDownViewResource(android.R.layout.simple_spinner_dropdown_item);
            deviceSpinner.setAdapter(spinnerAdapter);
            if (preferredIndex >= 0) deviceSpinner.setSelection(preferredIndex);
            setStatus(display.isEmpty() ? "Нет сопряжённых устройств" : "Найдено устройств: " + pairedDevices.size(), false);
        } catch (SecurityException e) {
            setStatus("Разреши доступ «Устройства поблизости»", false);
        }
    }

    private void toggleConnection() {
        synchronized (socketLock) {
            if (socket != null && socket.isConnected()) {
                disconnect();
                return;
            }
        }
        if (connecting) return;
        if (!hasBluetoothPermission()) {
            requestBluetoothPermission();
            return;
        }

        int index = deviceSpinner.getSelectedItemPosition();
        if (index < 0 || index >= pairedDevices.size()) {
            Toast.makeText(this, "Сначала сопряги JDY-31 в настройках Bluetooth", Toast.LENGTH_LONG).show();
            return;
        }

        BluetoothDevice device = pairedDevices.get(index);
        preferences.edit().putString(PREF_DEVICE, device.getAddress()).apply();
        connecting = true;
        connectButton.setEnabled(false);
        connectButton.setText("Подключение…");
        setStatus("Подключаемся к " + safeName(device) + "…", false);

        new Thread(() -> {
            BluetoothSocket candidate = null;
            try {
                // Device is already paired. Discovery is intentionally not started/cancelled.
                try {
                    candidate = device.createRfcommSocketToServiceRecord(SPP_UUID);
                    candidate.connect();
                } catch (IOException first) {
                    if (candidate != null) try { candidate.close(); } catch (IOException ignored) {}
                    candidate = device.createInsecureRfcommSocketToServiceRecord(SPP_UUID);
                    candidate.connect();
                }
                OutputStream stream = candidate.getOutputStream();
                synchronized (socketLock) {
                    socket = candidate;
                    output = stream;
                }
                runOnUiThread(() -> {
                    connecting = false;
                    connectButton.setEnabled(true);
                    connectButton.setText("Отключить");
                    setStatus("Подключено к " + safeName(device), true);
                });
            } catch (Exception e) {
                if (candidate != null) try { candidate.close(); } catch (IOException ignored) {}
                runOnUiThread(() -> {
                    connecting = false;
                    connectButton.setEnabled(true);
                    connectButton.setText("Подключить");
                    setStatus("Ошибка подключения: " + readableError(e), false);
                    Toast.makeText(this, "JDY-31 должен быть сопряжён и не занят другим устройством", Toast.LENGTH_LONG).show();
                });
            }
        }, "manbo-bluetooth-connect").start();
    }

    private void disconnect() {
        synchronized (socketLock) {
            try { if (socket != null) socket.close(); } catch (IOException ignored) {}
            socket = null;
            output = null;
        }
        connecting = false;
        connectButton.setEnabled(true);
        connectButton.setText("Подключить");
        setStatus("Отключено", false);
    }

    private void sendCommand(int code, String label) {
        if (commandQueue.isShutdown()) return;
        commandQueue.execute(() -> {
            try {
                synchronized (socketLock) {
                    if (output == null || socket == null || !socket.isConnected()) {
                        runOnUiThread(() -> Toast.makeText(this, "Сначала подключи JDY-31", Toast.LENGTH_SHORT).show());
                        return;
                    }
                    output.write(code & 0xFF);
                }
                runOnUiThread(() -> {
                    if (lastCommand != null) lastCommand.setText(String.format("Отправлено: %s  ·  0x%02X", label, code));
                });
            } catch (IOException | SecurityException e) {
                runOnUiThread(() -> {
                    setStatus("Связь потеряна: " + readableError(e), false);
                    disconnect();
                });
            }
        });
    }

    private String safeName(BluetoothDevice device) {
        try {
            String name = device.getName();
            return name == null ? device.getAddress() : name;
        } catch (SecurityException e) {
            return "JDY-31";
        }
    }

    private String readableError(Exception e) {
        String message = e.getMessage();
        if (message == null || message.trim().isEmpty()) return e.getClass().getSimpleName();
        return message;
    }

    private void setStatus(String message, boolean connected) {
        if (statusText == null) return;
        statusText.setText(" " + message);
        statusText.setTextColor(connected ? GREEN : MUTED);
        statusDot.setTextColor(connected ? GREEN : YELLOW);
    }

    @Override
    public void onRequestPermissionsResult(int requestCode, String[] permissions, int[] grantResults) {
        super.onRequestPermissionsResult(requestCode, permissions, grantResults);
        if (requestCode == REQ_BT_CONNECT) {
            if (grantResults.length > 0 && grantResults[0] == PackageManager.PERMISSION_GRANTED) refreshPairedDevices();
            else setStatus("Без разрешения Bluetooth подключение невозможно", false);
        }
    }

    @Override
    protected void onActivityResult(int requestCode, int resultCode, Intent data) {
        super.onActivityResult(requestCode, resultCode, data);
        if (requestCode == REQ_ENABLE_BT) refreshPairedDevices();
    }

    @Override
    protected void onDestroy() {
        commandQueue.shutdownNow();
        synchronized (socketLock) {
            try { if (socket != null) socket.close(); } catch (IOException ignored) {}
            socket = null;
            output = null;
        }
        super.onDestroy();
    }
}
