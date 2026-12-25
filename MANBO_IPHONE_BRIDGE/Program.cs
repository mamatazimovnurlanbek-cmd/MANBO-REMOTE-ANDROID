using System.Collections.Concurrent;
using System.IO.Ports;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

internal static class Program
{
    private static readonly HashSet<int> AllowedCommands = new()
    {
        0x29, 0x30, 0x31, 0x32, 0x33, 0x34, 0x35, 0x36, 0x37, 0x38, 0x39,
        0x40, 0x41, 0x42, 0x43, 0x44, 0x45, 0x46, 0x47, 0x48, 0x49
    };
    private static readonly object SerialLock = new();
    private static string _serialPort = "COM3";
    private static int _httpPort = 8765;

    private static async Task Main(string[] args)
    {
        if (args.Length > 0 && !string.IsNullOrWhiteSpace(args[0])) _serialPort = args[0].Trim();
        if (args.Length > 1 && int.TryParse(args[1], out var p) && p is > 0 and < 65536) _httpPort = p;

        Console.OutputEncoding = Encoding.UTF8;
        Console.WriteLine("========================================");
        Console.WriteLine("         MANBO iPHONE WI-FI BRIDGE");
        Console.WriteLine("========================================");
        Console.WriteLine($"Bluetooth COM: {_serialPort}  |  UART: 9600 8N1");
        Console.WriteLine($"HTTP bridge:   http://0.0.0.0:{_httpPort}");
        Console.WriteLine();
        Console.WriteLine("Подключи iPhone и компьютер к одной Wi-Fi сети.");
        Console.WriteLine("В приложении MANBO Remote укажи один из адресов ниже:");
        foreach (var ip in GetLocalIPv4())
            Console.WriteLine($"  http://{ip}:{_httpPort}");
        Console.WriteLine();
        Console.WriteLine("Если Windows спросит о брандмауэре — разреши доступ");
        Console.WriteLine("только для частных сетей. Остановить мост: Ctrl+C.");
        Console.WriteLine();

        var listener = new TcpListener(IPAddress.Any, _httpPort);
        listener.Start();
        Console.WriteLine("МОСТ ЗАПУЩЕН. Ожидаю команды от iPhone…");
        while (true)
        {
            var client = await listener.AcceptTcpClientAsync();
            _ = Task.Run(() => HandleClient(client));
        }
    }

    private static IEnumerable<string> GetLocalIPv4()
    {
        foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (nic.OperationalStatus != OperationalStatus.Up) continue;
            if (nic.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
            foreach (var address in nic.GetIPProperties().UnicastAddresses)
            {
                if (address.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                var ip = address.Address;
                if (IPAddress.IsLoopback(ip)) continue;
                yield return ip.ToString();
            }
        }
    }

    private static async Task HandleClient(TcpClient client)
    {
        using (client)
        {
            try
            {
                client.ReceiveTimeout = 4000;
                client.SendTimeout = 4000;
                var stream = client.GetStream();
                var headBytes = await ReadHeaders(stream);
                if (headBytes.Length == 0) return;

                var headerText = Encoding.ASCII.GetString(headBytes);
                var lines = headerText.Split("\r\n", StringSplitOptions.None);
                var requestLine = lines[0].Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (requestLine.Length < 2)
                {
                    await Respond(stream, 400, new { ok = false, error = "bad request" });
                    return;
                }

                var method = requestLine[0].ToUpperInvariant();
                var path = requestLine[1].Split('?')[0];
                if (method == "OPTIONS")
                {
                    await Respond(stream, 200, new { ok = true });
                    return;
                }

                if (method == "GET" && path == "/health")
                {
                    await Respond(stream, 200, new { ok = true, app = "MANBO Bridge", port = _serialPort });
                    return;
                }

                if (method == "POST" && path == "/command")
                {
                    var length = 0;
                    foreach (var line in lines.Skip(1))
                    {
                        var split = line.Split(':', 2);
                        if (split.Length == 2 && split[0].Trim().Equals("Content-Length", StringComparison.OrdinalIgnoreCase))
                            int.TryParse(split[1].Trim(), out length);
                    }
                    if (length is <= 0 or > 2048)
                    {
                        await Respond(stream, 400, new { ok = false, error = "invalid content length" });
                        return;
                    }
                    var body = await ReadBody(stream, length);
                    using var doc = JsonDocument.Parse(body);
                    if (!doc.RootElement.TryGetProperty("code", out var codeElement) || !codeElement.TryGetInt32(out var code) || !AllowedCommands.Contains(code))
                    {
                        await Respond(stream, 400, new { ok = false, error = "unsupported command" });
                        return;
                    }

                    lock (SerialLock)
                    {
                        using var serial = new SerialPort(_serialPort, 9600, Parity.None, 8, StopBits.One)
                        {
                            WriteTimeout = 1200
                        };
                        serial.Open();
                        var payload = new[] { (byte)code };
                        serial.Write(payload, 0, 1);
                        serial.Close();
                    }
                    Console.WriteLine($"[{DateTime.Now:HH:mm:ss.fff}] {code:X2} отправлено в {_serialPort}");
                    await Respond(stream, 200, new { ok = true, code, port = _serialPort });
                    return;
                }

                await Respond(stream, 404, new { ok = false, error = "not found" });
            }
            catch (Exception ex)
            {
                Console.WriteLine("Ошибка клиента: " + ex.Message);
                try
                {
                    var stream = client.GetStream();
                    await Respond(stream, 500, new { ok = false, error = ex.Message });
                }
                catch { }
            }
        }
    }

    private static async Task<byte[]> ReadHeaders(NetworkStream stream)
    {
        using var buffer = new MemoryStream();
        var match = 0;
        var marker = new byte[] { 13, 10, 13, 10 };
        while (buffer.Length < 16384)
        {
            var one = new byte[1];
            var n = await stream.ReadAsync(one);
            if (n == 0) break;
            buffer.WriteByte(one[0]);
            if (one[0] == marker[match]) match++;
            else match = one[0] == marker[0] ? 1 : 0;
            if (match == 4) break;
        }
        return buffer.ToArray();
    }

    private static async Task<byte[]> ReadBody(NetworkStream stream, int length)
    {
        var body = new byte[length];
        var offset = 0;
        while (offset < length)
        {
            var read = await stream.ReadAsync(body.AsMemory(offset, length - offset));
            if (read == 0) throw new IOException("Не удалось прочитать тело HTTP запроса");
            offset += read;
        }
        return body;
    }

    private static async Task Respond(NetworkStream stream, int status, object value)
    {
        var body = JsonSerializer.SerializeToUtf8Bytes(value);
        var reason = status switch { 200 => "OK", 400 => "Bad Request", 404 => "Not Found", _ => "Internal Server Error" };
        var headers = Encoding.ASCII.GetBytes(
            $"HTTP/1.1 {status} {reason}\r\n" +
            "Content-Type: application/json; charset=utf-8\r\n" +
            $"Content-Length: {body.Length}\r\n" +
            "Access-Control-Allow-Origin: *\r\n" +
            "Access-Control-Allow-Methods: GET, POST, OPTIONS\r\n" +
            "Access-Control-Allow-Headers: Content-Type\r\n" +
            "Connection: close\r\n\r\n");
        await stream.WriteAsync(headers);
        await stream.WriteAsync(body);
        await stream.FlushAsync();
    }
}
