MANBO CONTROL 4.0 (.NET / C#) — сборка Windows EXE через GitHub Actions

В ZIP два элемента:
- MANBO_CONTROL_DOTNET/ — исходный проект Windows-приложения.
- .github/workflows/build-windows.yml — облачная сборка EXE.

Как получить EXE:
1. Распакуй ZIP.
2. Открой свой GitHub-репозиторий MANBO-REMOTE-ANDROID.
3. Нажми Add file -> Upload files.
4. Загрузить папку MANBO_CONTROL_DOTNET и файл .github/workflows/build-windows.yml, сохранив путь .github/workflows/build-windows.yml в корне репозитория.
5. Нажми Commit changes.
6. Открой Actions -> Build MANBO CONTROL Windows.
7. После зелёной галочки скачай Artifact MANBO-CONTROL-4.0-WINDOWS.zip.
8. Распакуй архив и запусти MANBO_CONTROL.exe.

Для работы робота:
- Windows Bluetooth должен быть сопряжён с JDY-31-SPP.
- Использовать исходящий COM-порт (на текущем ПК это COM3).
- Закрыть Python MANBO CONTROL и Android-пульт: JDY-31 обслуживает один активный SPP-клиент.

Почему .NET:
PowerShell тест пользователя на COM3 (открыть -> отправить 0x31 -> закрыть) сработал мгновенно. Это приложение использует тот же System.IO.Ports.SerialPort и такую же короткую COM-сессию для каждой команды, вместо постоянного pySerial соединения.

Приложение поддерживает команды BlueTooth.c, сохранение COM-порта, обновление списка портов, голосовое управление при наличии в Windows распознавателя ru-RU. Для каждого нажатия создаётся отдельная очередь отправки; интерфейс не ждёт открытия COM.
