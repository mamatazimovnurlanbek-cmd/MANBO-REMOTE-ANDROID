package com.manbo.remote;

import android.Manifest;
import android.app.Activity;
import android.bluetooth.BluetoothAdapter;
import android.bluetooth.BluetoothDevice;
import android.bluetooth.BluetoothSocket;
import android.content.Intent;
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
import java.util.Set;
import java.util.UUID;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;

public class MainActivity extends Activity {
    private static final int REQ_BT_CONNECT = 501;
    private static final int REQ_ENABLE_BT = 502;
    private static final UUID SPP_UUID = UUID.fromString("00001101-0000-1000-8000-00805F9B34FB");

    private final int BG = Color.rgb(10, 16, 32);
    private final int PANEL = Color.rgb(19, 29, 51);
    private final int PANEL_2 = Color.rgb(25, 38, 65);
    private final int TEXT = Color.rgb(239, 246, 255);
    private final int MUTED = Color.rgb(151, 166, 190);
    private final int ACCENT = Color.rgb(94, 234, 212);
    private final int BLUE = Color.rgb(96, 165, 250);
    private final int WARN = Color.rgb(251, 191, 36);

    private BluetoothAdapter bluetoothAdapter;
    private BluetoothSocket socket;
    private OutputStream output;
    private final Object outputLock = new Object();
    private final ExecutorService commandQueue = Executors.newSingleThreadExecutor();
    private final ArrayList<BluetoothDevice> pairedDevices = new ArrayList<>();
    private Spinner deviceSpinner;
    private ArrayAdapter<String> spinnerAdapter;
    private TextView connectionStatus;
    private TextView lastCommand;
    private Button connectButton;

    @Override
    public void onCreate(Bundle savedInstanceState) {
        super.onCreate(savedInstanceState);
        getWindow().setStatusBarColor(BG);
        getWindow().setNavigationBarColor(BG);
        getWindow().getDecorView().setSystemUiVisibility(0);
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
        root.setPadding(dp(18), dp(18), dp(18), dp(28));
        scroll.addView(root);

        LinearLayout brandRow = new LinearLayout(this);
        brandRow.setGravity(Gravity.CENTER_VERTICAL);
        TextView logo = text("M", 20, ACCENT, true);
        logo.setGravity(Gravity.CENTER);
        logo.setBackground(round(PANEL_2, 16, ACCENT, 1));
        LinearLayout.LayoutParams logoLp = new LinearLayout.LayoutParams(dp(48), dp(48));
        brandRow.addView(logo, logoLp);
        LinearLayout brandText = new LinearLayout(this);
        brandText.setOrientation(LinearLayout.VERTICAL);
        brandText.setPadding(dp(12), 0, 0, 0);
        brandText.addView(text("MANBO", 22, TEXT, true));
        brandText.addView(text("ROBOT REMOTE  ·  ANDROID", 10, MUTED, true));
        brandRow.addView(brandText, new LinearLayout.LayoutParams(0, -2, 1));
        TextView version = text("V1.0", 11, ACCENT, true);
        version.setPadding(dp(10), dp(7), dp(10), dp(7));
        version.setBackground(round(PANEL_2, 20, Color.TRANSPARENT, 0));
        brandRow.addView(version);
        root.addView(brandRow);
        addSpace(root, 18);

        LinearLayout connCard = card(root);
        addSectionTitle(connCard, "BLUETOOTH CONNECTION", "Connect directly to JDY-31 SPP");
        deviceSpinner = new Spinner(this);
        deviceSpinner.setBackground(round(PANEL_2, 13, Color.rgb(49, 66, 96), 1));
        deviceSpinner.setPadding(dp(10), dp(5), dp(10), dp(5));
        connCard.addView(deviceSpinner, new LinearLayout.LayoutParams(-1, dp(50)));
        addSpace(connCard, 10);
        LinearLayout connButtons = new LinearLayout(this);
        connButtons.setOrientation(LinearLayout.HORIZONTAL);
        Button refresh = smallButton("Обновить", PANEL_2, TEXT);
        refresh.setOnClickListener(v -> refreshPairedDevices());
        connButtons.addView(refresh, new LinearLayout.LayoutParams(0, dp(48), 1));
        addSpaceHorizontal(connButtons, 8);
        Button pair = smallButton("Настройки", PANEL_2, TEXT);
        pair.setOnClickListener(v -> startActivity(new Intent(Settings.ACTION_BLUETOOTH_SETTINGS)));
        connButtons.addView(pair, new LinearLayout.LayoutParams(0, dp(48), 1));
        addSpaceHorizontal(connButtons, 8);
        connectButton = smallButton("Подключить", ACCENT, BG);
        connectButton.setOnClickListener(v -> toggleConnection());
        connButtons.addView(connectButton, new LinearLayout.LayoutParams(0, dp(48), 1.25f));
        connCard.addView(connButtons);
        addSpace(connCard, 12);
        LinearLayout statusRow = new LinearLayout(this);
        statusRow.setGravity(Gravity.CENTER_VERTICAL);
        TextView dot = text("●", 13, WARN, true);
        statusRow.addView(dot);
        connectionStatus = text(" Не подключено", 12, MUTED, true);
        statusRow.addView(connectionStatus);
        connCard.addView(statusRow);
        addSpace(root, 16);

        LinearLayout moveCard = card(root);
        addSectionTitle(moveCard, "MOVEMENT", "Удерживай направление — отпусти для остановки");
        LinearLayout row1 = centeredRow(moveCard);
        addSpace(row1, 0);
        addMoveButton(row1, "↑", "ВПЕРЁД", 0x33);
        LinearLayout row2 = centeredRow(moveCard);
        addMoveButton(row2, "←", "НАЛЕВО", 0x35);
        Button center = smallButton("СТОЙ", PANEL_2, ACCENT);
        center.setTextSize(12);
        center.setOnClickListener(v -> sendCommand(0x31, "Встать / остановить движение"));
        LinearLayout.LayoutParams centerLp = new LinearLayout.LayoutParams(0, dp(76), 1);
        centerLp.setMargins(dp(6), 0, dp(6), 0);
        row2.addView(center, centerLp);
        addMoveButton(row2, "→", "НАПРАВО", 0x36);
        LinearLayout row3 = centeredRow(moveCard);
        addSpace(row3, 0);
        addMoveButton(row3, "↓", "НАЗАД", 0x34);
        addSpace(root, 16);

        LinearLayout poseCard = card(root);
        addSectionTitle(poseCard, "POSES", "Положения робота");
        addButtonGrid(poseCard, new String[][]{{"Встать", "Сесть"}, {"Лечь", "Расслабиться"}}, new int[][]{{0x31, 0x30}, {0x32, 0x29}});
        addSpace(root, 16);

        LinearLayout actionCard = card(root);
        addSectionTitle(actionCard, "ACTIONS", "Трюки и поведение");
        addButtonGrid(actionCard, new String[][]{{"Приветствие", "Хвост"}, {"Покачиваться", "Прыжок вперёд"}, {"Прыжок назад", "Скорость движения +"}, {"Скорость покачивания +", ""}},
                new int[][]{{0x43, 0x40}, {0x37, 0x41}, {0x42, 0x38}, {0x39, -1}});
        addSpace(root, 16);

        LinearLayout ledCard = card(root);
        addSectionTitle(ledCard, "LIGHTING", "Подсветка и эффект дыхания");
        addButtonGrid(ledCard, new String[][]{{"Свет ВКЛ", "Свет ВЫКЛ"}, {"Дыхание ВКЛ", "Дыхание ВЫКЛ"}},
                new int[][]{{0x44, 0x45}, {0x46, 0x47}});
        addSpace(root, 16);

        LinearLayout voiceCard = card(root);
        addSectionTitle(voiceCard, "VOICE MODULE", "Голосовое управление робота");
        TextView voiceInfo = text("В роботе предусмотрен отдельный UART для голосового модуля. Приложение не перехватывает микрофон телефона: распознавание выполняет модуль на самом роботе, если в нём загружена модель с командами.", 12, MUTED, false);
        voiceInfo.setLineSpacing(dp(3), 1f);
        voiceCard.addView(voiceInfo);
        addSpace(root, 16);

        LinearLayout footer = card(root);
        footer.setPadding(dp(15), dp(14), dp(15), dp(14));
        footer.addView(text("ПРОТОКОЛ  ·  SPP / 9600 BAUD / 8N1", 10, ACCENT, true));
        addSpace(footer, 5);
        lastCommand = text("Последняя команда: —", 11, MUTED, false);
        footer.addView(lastCommand);
        TextView safety = text("Проверяй движения на полу и держи робота под контролем. Отдельной команды STOP в исходном протоколе нет: отпускание направления отправляет команду «Встать» (0x31).", 10, WARN, false);
        safety.setPadding(0, dp(8), 0, 0);
        footer.addView(safety);

        setContentView(scroll);
    }

    private void refreshPairedDevices() {
        if (bluetoothAdapter == null) {
            setStatus("Bluetooth не поддерживается этим телефоном", false);
            return;
        }
        if (!hasConnectPermission()) {
            requestConnectPermission();
            return;
        }
        if (!bluetoothAdapter.isEnabled()) {
            setStatus("Включи Bluetooth на телефоне", false);
            startActivityForResult(new Intent(BluetoothAdapter.ACTION_REQUEST_ENABLE), REQ_ENABLE_BT);
            return;
        }
        pairedDevices.clear();
        ArrayList<String> names = new ArrayList<>();
        try {
            Set<BluetoothDevice> bonded = bluetoothAdapter.getBondedDevices();
            for (BluetoothDevice device : bonded) {
                pairedDevices.add(device);
                String name = device.getName();
                if (name == null || name.trim().isEmpty()) name = "Bluetooth device";
                names.add(name + "  ·  " + device.getAddress());
            }
        } catch (SecurityException e) {
            setStatus("Нет разрешения Bluetooth", false);
        }
        if (names.isEmpty()) names.add("Нет сопряжённых устройств — открой Настройки");
        spinnerAdapter = new ArrayAdapter<String>(this, android.R.layout.simple_spinner_item, names) {
            @Override
            public View getView(int position, View convertView, ViewGroup parent) {
                TextView view = (TextView) super.getView(position, convertView, parent);
                view.setTextColor(TEXT);
                view.setTextSize(13);
                return view;
            }
            @Override
            public View getDropDownView(int position, View convertView, ViewGroup parent) {
                TextView view = (TextView) super.getDropDownView(position, convertView, parent);
                view.setTextColor(TEXT);
                view.setTextSize(13);
                view.setBackgroundColor(PANEL_2);
                view.setPadding(dp(12), dp(12), dp(12), dp(12));
                return view;
            }
        };
        spinnerAdapter.setDropDownViewResource(android.R.layout.simple_spinner_dropdown_item);
        deviceSpinner.setAdapter(spinnerAdapter);
        setStatus(pairedDevices.size() + " сопряжённых устройств", false);
    }

    private void toggleConnection() {
        if (socket != null && socket.isConnected()) {
            disconnect();
            return;
        }
        if (!hasConnectPermission()) {
            requestConnectPermission();
            return;
        }
        int index = deviceSpinner.getSelectedItemPosition();
        if (index < 0 || index >= pairedDevices.size()) {
            Toast.makeText(this, "Сначала подключи JDY-31 в настройках Bluetooth телефона", Toast.LENGTH_LONG).show();
            return;
        }
        BluetoothDevice device = pairedDevices.get(index);
        setStatus("Подключение к " + safeName(device) + "…", false);
        connectButton.setText("Подключаем…");
        new Thread(() -> {
            BluetoothSocket candidate = null;
            try {
                bluetoothAdapter.cancelDiscovery();
                try {
                    candidate = device.createRfcommSocketToServiceRecord(SPP_UUID);
                    candidate.connect();
                } catch (IOException first) {
                    if (candidate != null) try { candidate.close(); } catch (IOException ignored) {}
                    candidate = device.createInsecureRfcommSocketToServiceRecord(SPP_UUID);
                    candidate.connect();
                }
                OutputStream stream = candidate.getOutputStream();
                synchronized (outputLock) {
                    socket = candidate;
                    output = stream;
                }
                runOnUiThread(() -> {
                    setStatus("Подключено: " + safeName(device), true);
                    connectButton.setText("Отключить");
                });
            } catch (Exception e) {
                if (candidate != null) try { candidate.close(); } catch (IOException ignored) {}
                runOnUiThread(() -> {
                    setStatus("Не удалось подключиться: " + shortError(e), false);
                    connectButton.setText("Подключить");
                    Toast.makeText(this, "Проверь, что JDY-31 сопряжён и не занят другим устройством", Toast.LENGTH_LONG).show();
                });
            }
        }, "jdy31-connect").start();
    }

    private void disconnect() {
        new Thread(() -> {
            synchronized (outputLock) {
                try { if (socket != null) socket.close(); } catch (IOException ignored) {}
                socket = null;
                output = null;
            }
            runOnUiThread(() -> {
                setStatus("Отключено", false);
                connectButton.setText("Подключить");
            });
        }, "jdy31-disconnect").start();
    }

    private void sendCommand(int command, String label) {
        // A single queue preserves press/release byte order for movement controls.
        commandQueue.execute(() -> {
            try {
                synchronized (outputLock) {
                    if (output == null || socket == null || !socket.isConnected()) {
                        runOnUiThread(() -> Toast.makeText(this, "Сначала подключи JDY-31", Toast.LENGTH_SHORT).show());
                        return;
                    }
                    output.write(command & 0xFF);
                    output.flush();
                }
                runOnUiThread(() -> {
                    if (lastCommand != null) lastCommand.setText(String.format("Последняя команда: %s  ·  0x%02X", label, command));
                });
            } catch (IOException e) {
                runOnUiThread(() -> {
                    setStatus("Связь потеряна", false);
                    connectButton.setText("Подключить");
                });
                disconnect();
            }
        });
    }

    private void addMoveButton(LinearLayout row, String symbol, String label, int command) {
        LinearLayout wrapper = new LinearLayout(this);
        wrapper.setOrientation(LinearLayout.VERTICAL);
        wrapper.setGravity(Gravity.CENTER);
        Button button = smallButton(symbol, PANEL_2, TEXT);
        button.setTextSize(24);
        button.setOnTouchListener((v, event) -> {
            if (event.getAction() == MotionEvent.ACTION_DOWN) {
                sendCommand(command, label);
                v.setAlpha(0.72f);
                return true;
            } else if (event.getAction() == MotionEvent.ACTION_UP || event.getAction() == MotionEvent.ACTION_CANCEL) {
                sendCommand(0x31, "Встать / отпустить движение");
                v.setAlpha(1f);
                return true;
            }
            return true;
        });
        wrapper.addView(button, new LinearLayout.LayoutParams(dp(72), dp(58)));
        TextView caption = text(label, 9, MUTED, true);
        caption.setGravity(Gravity.CENTER);
        LinearLayout.LayoutParams cap = new LinearLayout.LayoutParams(-1, dp(18));
        cap.topMargin = dp(3);
        wrapper.addView(caption, cap);
        LinearLayout.LayoutParams lp = new LinearLayout.LayoutParams(0, -2, 1);
        lp.setMargins(dp(4), dp(4), dp(4), dp(4));
        row.addView(wrapper, lp);
    }

    private void addButtonGrid(LinearLayout parent, String[][] labels, int[][] commands) {
        for (int r = 0; r < labels.length; r++) {
            LinearLayout row = new LinearLayout(this);
            row.setOrientation(LinearLayout.HORIZONTAL);
            row.setGravity(Gravity.CENTER_VERTICAL);
            for (int c = 0; c < labels[r].length; c++) {
                final int command = commands[r][c];
                Button b = smallButton(labels[r][c].isEmpty() ? "—" : labels[r][c], PANEL_2, TEXT);
                b.setTextSize(12);
                b.setEnabled(command >= 0);
                b.setAlpha(command >= 0 ? 1f : 0f);
                if (command >= 0) b.setOnClickListener(v -> sendCommand(command, labelsFor(command)));
                LinearLayout.LayoutParams lp = new LinearLayout.LayoutParams(0, dp(48), 1);
                lp.setMargins(dp(3), dp(4), dp(3), dp(4));
                row.addView(b, lp);
            }
            parent.addView(row);
        }
    }

    private String labelsFor(int command) {
        switch (command) {
            case 0x29: return "Расслабиться";
            case 0x30: return "Сесть";
            case 0x31: return "Встать";
            case 0x32: return "Лечь";
            case 0x37: return "Покачиваться";
            case 0x38: return "Скорость движения";
            case 0x39: return "Скорость покачивания";
            case 0x40: return "Хвост";
            case 0x41: return "Прыжок вперёд";
            case 0x42: return "Прыжок назад";
            case 0x43: return "Приветствие";
            case 0x44: return "Свет включён";
            case 0x45: return "Свет выключен";
            case 0x46: return "Дыхание включено";
            case 0x47: return "Дыхание выключено";
            default: return "Команда";
        }
    }

    private LinearLayout card(LinearLayout parent) {
        LinearLayout box = new LinearLayout(this);
        box.setOrientation(LinearLayout.VERTICAL);
        box.setPadding(dp(15), dp(15), dp(15), dp(15));
        box.setBackground(round(PANEL, 20, Color.rgb(36, 51, 78), 1));
        LinearLayout.LayoutParams lp = new LinearLayout.LayoutParams(-1, -2);
        parent.addView(box, lp);
        return box;
    }

    private void addSectionTitle(LinearLayout parent, String title, String subtitle) {
        parent.addView(text(title, 11, ACCENT, true));
        TextView sub = text(subtitle, 12, MUTED, false);
        sub.setPadding(0, dp(5), 0, dp(11));
        parent.addView(sub);
    }

    private LinearLayout centeredRow(LinearLayout parent) {
        LinearLayout row = new LinearLayout(this);
        row.setOrientation(LinearLayout.HORIZONTAL);
        row.setGravity(Gravity.CENTER);
        parent.addView(row, new LinearLayout.LayoutParams(-1, -2));
        return row;
    }

    private Button smallButton(String label, int background, int foreground) {
        Button b = new Button(this);
        b.setText(label);
        b.setAllCaps(false);
        b.setTextColor(foreground);
        b.setTextSize(13);
        b.setTypeface(Typeface.DEFAULT, Typeface.BOLD);
        b.setPadding(dp(7), dp(4), dp(7), dp(4));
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

    private void setStatus(String message, boolean connected) {
        if (connectionStatus != null) connectionStatus.setText((connected ? " ● " : " ○ ") + message);
        if (connectionStatus != null) connectionStatus.setTextColor(connected ? ACCENT : MUTED);
    }

    private String safeName(BluetoothDevice device) {
        try {
            String name = device.getName();
            return name == null ? device.getAddress() : name;
        } catch (SecurityException e) {
            return "JDY-31";
        }
    }

    private String shortError(Exception e) {
        String m = e.getMessage();
        return m == null ? e.getClass().getSimpleName() : m;
    }

    private boolean hasConnectPermission() {
        return Build.VERSION.SDK_INT < 31 || checkSelfPermission(Manifest.permission.BLUETOOTH_CONNECT) == PackageManager.PERMISSION_GRANTED;
    }

    private void requestConnectPermission() {
        if (Build.VERSION.SDK_INT >= 31) {
            requestPermissions(new String[]{Manifest.permission.BLUETOOTH_CONNECT}, REQ_BT_CONNECT);
        }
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

    @Override
    public void onRequestPermissionsResult(int requestCode, String[] permissions, int[] grantResults) {
        super.onRequestPermissionsResult(requestCode, permissions, grantResults);
        if (requestCode == REQ_BT_CONNECT) {
            if (grantResults.length > 0 && grantResults[0] == PackageManager.PERMISSION_GRANTED) refreshPairedDevices();
            else Toast.makeText(this, "Нужно разрешение «Устройства поблизости» для Bluetooth", Toast.LENGTH_LONG).show();
        }
    }

    @Override
    protected void onDestroy() {
        super.onDestroy();
        commandQueue.shutdownNow();
        synchronized (outputLock) {
            try { if (socket != null) socket.close(); } catch (IOException ignored) {}
            socket = null;
            output = null;
        }
    }
}
