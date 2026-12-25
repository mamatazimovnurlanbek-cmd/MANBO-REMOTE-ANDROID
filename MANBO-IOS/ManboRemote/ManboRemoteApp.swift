import SwiftUI
import Foundation

@main
struct ManboRemoteApp: App {
    var body: some Scene {
        WindowGroup {
            ContentView()
                .preferredColorScheme(.dark)
        }
    }
}

@MainActor
final class BridgeModel: ObservableObject {
    @Published var address = UserDefaults.standard.string(forKey: "bridgeAddress") ?? "http://192.168.1.100:8765"
    @Published var status = "Укажи адрес компьютера"
    @Published var connected = false
    @Published var lastCommand = "Команды ещё не отправлялись"
    @Published var isBusy = false

    private struct PendingCommand {
        let code: Int
        let label: String
    }
    private var pending: [PendingCommand] = []
    private var isSending = false

    private func baseURL() throws -> URL {
        let cleaned = address.trimmingCharacters(in: .whitespacesAndNewlines)
            .trimmingCharacters(in: CharacterSet(charactersIn: "/"))
        guard let url = URL(string: cleaned), url.scheme == "http", url.host != nil else {
            throw BridgeError.badAddress
        }
        return url
    }

    func checkConnection() {
        isBusy = true
        status = "Проверяю Wi-Fi мост…"
        Task {
            do {
                let base = try baseURL()
                var request = URLRequest(url: base.appendingPathComponent("health"))
                request.httpMethod = "GET"
                request.timeoutInterval = 3
                let (data, response) = try await URLSession.shared.data(for: request)
                guard let http = response as? HTTPURLResponse, http.statusCode == 200 else {
                    throw BridgeError.serverResponse
                }
                let json = (try? JSONSerialization.jsonObject(with: data)) as? [String: Any]
                guard json?["ok"] as? Bool == true else { throw BridgeError.serverResponse }
                UserDefaults.standard.set(address, forKey: "bridgeAddress")
                connected = true
                let port = json?["port"] as? String ?? "COM3"
                status = "Связь с компьютером установлена · \(port)"
            } catch {
                connected = false
                status = readable(error)
            }
            isBusy = false
        }
    }

    func send(_ code: Int, label: String) {
        pending.append(PendingCommand(code: code, label: label))
        processNext()
    }

    private func processNext() {
        guard !isSending, !pending.isEmpty else { return }
        let item = pending.removeFirst()
        isSending = true
        Task {
            do {
                let base = try baseURL()
                var request = URLRequest(url: base.appendingPathComponent("command"))
                request.httpMethod = "POST"
                request.timeoutInterval = 3
                request.setValue("application/json", forHTTPHeaderField: "Content-Type")
                request.httpBody = try JSONSerialization.data(withJSONObject: ["code": item.code])
                let (data, response) = try await URLSession.shared.data(for: request)
                guard let http = response as? HTTPURLResponse, http.statusCode == 200 else {
                    throw BridgeError.serverResponse
                }
                let json = (try? JSONSerialization.jsonObject(with: data)) as? [String: Any]
                guard json?["ok"] as? Bool == true else {
                    throw BridgeError.serverResponse
                }
                connected = true
                lastCommand = "Отправлено: \(item.label) · 0x\(String(item.code, radix: 16, uppercase: true))"
                status = "Команда доставлена компьютеру"
            } catch {
                connected = false
                status = readable(error)
            }
            isSending = false
            processNext()
        }
    }

    private func readable(_ error: Error) -> String {
        if let e = error as? BridgeError {
            switch e {
            case .badAddress: return "Неверный адрес. Введи IP компьютера и порт 8765."
            case .serverResponse: return "Компьютер ответил ошибкой. Проверь мост и COM3."
            }
        }
        let ns = error as NSError
        if ns.code == -1009 || ns.code == -1001 {
            return "Нет ответа. Проверь Wi-Fi, IP компьютера и брандмауэр."
        }
        return "Нет связи: \(error.localizedDescription)"
    }
}

private enum BridgeError: Error {
    case badAddress
    case serverResponse
}

struct ContentView: View {
    @StateObject private var bridge = BridgeModel()
    private let teal = Color(red: 0.25, green: 0.88, blue: 0.76)
    private let background = Color(red: 0.025, green: 0.07, blue: 0.12)
    private let panel = Color(red: 0.055, green: 0.13, blue: 0.20)
    private let panel2 = Color(red: 0.085, green: 0.19, blue: 0.27)

    private let actions: [(String, Int, Color)] = [
        ("Приветствие", 0x43, Color(red: 0.13, green: 0.37, blue: 0.34)),
        ("Хвост", 0x40, Color(red: 0.39, green: 0.31, blue: 0.14)),
        ("Прыжок вперёд", 0x41, Color(red: 0.40, green: 0.20, blue: 0.27)),
        ("Прыжок назад", 0x42, Color(red: 0.24, green: 0.22, blue: 0.40)),
        ("Покачивание", 0x37, Color(red: 0.13, green: 0.28, blue: 0.40)),
        ("Скорость движения +", 0x38, Color(red: 0.13, green: 0.22, blue: 0.31)),
        ("Скорость покачивания +", 0x39, Color(red: 0.13, green: 0.22, blue: 0.31))
    ]

    var body: some View {
        ZStack {
            background.ignoresSafeArea()
            ScrollView(showsIndicators: false) {
                VStack(spacing: 15) {
                    header
                    connectionCard
                    movementCard
                    poseCard
                    actionsCard
                    lightingCard
                    voiceCard
                    footer
                }
                .padding(.horizontal, 16)
                .padding(.top, 12)
                .padding(.bottom, 28)
            }
        }
        .tint(teal)
    }

    private var header: some View {
        HStack(spacing: 13) {
            ZStack {
                RoundedRectangle(cornerRadius: 19).fill(teal).frame(width: 58, height: 58)
                Text("M").font(.system(size: 32, weight: .black, design: .rounded)).foregroundStyle(background)
            }
            VStack(alignment: .leading, spacing: 2) {
                Text("MANBO").font(.system(size: 27, weight: .black, design: .rounded)).tracking(1.2)
                Text("ПУЛЬТ УПРАВЛЕНИЯ РОБОТОМ").font(.system(size: 9, weight: .bold)).tracking(1.1).foregroundStyle(.white.opacity(0.53))
            }
            Spacer()
            Text("iOS").font(.system(size: 12, weight: .bold)).foregroundStyle(teal)
                .padding(.horizontal, 12).padding(.vertical, 8)
                .background(panel2, in: Capsule())
        }
        .padding(.vertical, 5)
    }

    private var connectionCard: some View {
        VStack(alignment: .leading, spacing: 12) {
            sectionHeader("WI-FI МОСТ", subtitle: "iPhone → компьютер → JDY-31 → робот")
            HStack(spacing: 8) {
                Image(systemName: "network").foregroundStyle(teal)
                TextField("http://192.168.1.100:8765", text: $bridge.address)
                    .font(.system(size: 14, weight: .medium, design: .monospaced))
                    .textInputAutocapitalization(.never)
                    .autocorrectionDisabled()
                    .keyboardType(.URL)
                    .submitLabel(.done)
            }
            .padding(.horizontal, 13).frame(height: 48)
            .background(panel2, in: RoundedRectangle(cornerRadius: 13))
            Button(action: bridge.checkConnection) {
                HStack(spacing: 8) {
                    if bridge.isBusy { ProgressView().tint(background) }
                    else { Image(systemName: "wifi") }
                    Text(bridge.isBusy ? "ПРОВЕРЯЮ…" : "ПОДКЛЮЧИТЬ К КОМПЬЮТЕРУ")
                        .font(.system(size: 12, weight: .heavy)).tracking(0.5)
                }
                .frame(maxWidth: .infinity).frame(height: 48)
                .foregroundStyle(background)
                .background(teal, in: RoundedRectangle(cornerRadius: 13))
            }
            .disabled(bridge.isBusy)
            HStack(alignment: .top, spacing: 8) {
                Circle().fill(bridge.connected ? Color.green : Color.orange).frame(width: 8, height: 8).padding(.top, 4)
                Text(bridge.status).font(.system(size: 11, weight: .semibold)).foregroundStyle(bridge.connected ? teal : .white.opacity(0.65))
                Spacer(minLength: 0)
            }
        }
        .padding(15).background(panel, in: RoundedRectangle(cornerRadius: 21))
        .overlay(RoundedRectangle(cornerRadius: 21).stroke(.white.opacity(0.07), lineWidth: 1))
    }

    private var movementCard: some View {
        VStack(alignment: .leading, spacing: 10) {
            sectionHeader("ДВИЖЕНИЕ", subtitle: "Удерживай направление · отпусти для команды «Встать»")
            VStack(spacing: 8) {
                HoldCommandButton(symbol: "arrow.up", title: "ВПЕРЁД", code: 0x33, send: bridge.send)
                HStack(spacing: 8) {
                    HoldCommandButton(symbol: "arrow.left", title: "НАЛЕВО", code: 0x35, send: bridge.send)
                    Button { bridge.send(0x31, label: "Стоп / встать") } label: {
                        VStack(spacing: 3) {
                            Image(systemName: "stop.fill").font(.system(size: 18, weight: .black))
                            Text("СТОП").font(.system(size: 11, weight: .heavy))
                            Text("ВСТАТЬ").font(.system(size: 9, weight: .bold)).opacity(0.75)
                        }
                        .frame(maxWidth: .infinity).frame(height: 82)
                        .foregroundStyle(Color(red: 1, green: 0.78, blue: 0.82))
                        .background(Color(red: 0.30, green: 0.14, blue: 0.21), in: RoundedRectangle(cornerRadius: 16))
                    }
                    HoldCommandButton(symbol: "arrow.right", title: "НАПРАВО", code: 0x36, send: bridge.send)
                }
                HoldCommandButton(symbol: "arrow.down", title: "НАЗАД", code: 0x34, send: bridge.send)
            }
        }
        .padding(15).background(panel, in: RoundedRectangle(cornerRadius: 21))
        .overlay(RoundedRectangle(cornerRadius: 21).stroke(.white.opacity(0.07), lineWidth: 1))
    }

    private var poseCard: some View {
        VStack(alignment: .leading, spacing: 11) {
            sectionHeader("ПОЗЫ", subtitle: "Основные положения робота")
            LazyVGrid(columns: [GridItem(.flexible()), GridItem(.flexible())], spacing: 8) {
                actionButton("Встать", icon: "figure.stand", code: 0x31)
                actionButton("Сесть", icon: "figure.seated.side", code: 0x30)
                actionButton("Лечь", icon: "bed.double", code: 0x32)
                actionButton("Расслабиться", icon: "moon.zzz", code: 0x29)
            }
        }
        .padding(15).background(panel, in: RoundedRectangle(cornerRadius: 21))
        .overlay(RoundedRectangle(cornerRadius: 21).stroke(.white.opacity(0.07), lineWidth: 1))
    }

    private var actionsCard: some View {
        VStack(alignment: .leading, spacing: 11) {
            sectionHeader("ТРЮКИ И ДЕЙСТВИЯ", subtitle: "Команды робота")
            LazyVGrid(columns: [GridItem(.flexible()), GridItem(.flexible())], spacing: 8) {
                ForEach(0..<actions.count, id: \.self) { index in
                    let item = actions[index]
                    Button { bridge.send(item.1, label: item.0) } label: {
                        HStack(spacing: 7) {
                            Circle().fill(teal.opacity(0.85)).frame(width: 6, height: 6)
                            Text(item.0).font(.system(size: 11, weight: .bold)).lineLimit(2).multilineTextAlignment(.leading)
                            Spacer(minLength: 0)
                        }
                        .padding(.horizontal, 11).frame(maxWidth: .infinity).frame(height: 48)
                        .foregroundStyle(.white.opacity(0.92))
                        .background(item.2, in: RoundedRectangle(cornerRadius: 13))
                    }
                }
            }
        }
        .padding(15).background(panel, in: RoundedRectangle(cornerRadius: 21))
        .overlay(RoundedRectangle(cornerRadius: 21).stroke(.white.opacity(0.07), lineWidth: 1))
    }

    private var lightingCard: some View {
        VStack(alignment: .leading, spacing: 11) {
            sectionHeader("ПОДСВЕТКА", subtitle: "LED и эффект дыхания")
            LazyVGrid(columns: [GridItem(.flexible()), GridItem(.flexible())], spacing: 8) {
                actionButton("Свет ВКЛ", icon: "lightbulb.fill", code: 0x44)
                actionButton("Свет ВЫКЛ", icon: "lightbulb.slash", code: 0x45)
                actionButton("Дыхание ВКЛ", icon: "waveform.path", code: 0x46)
                actionButton("Дыхание ВЫКЛ", icon: "pause", code: 0x47)
            }
        }
        .padding(15).background(panel, in: RoundedRectangle(cornerRadius: 21))
        .overlay(RoundedRectangle(cornerRadius: 21).stroke(.white.opacity(0.07), lineWidth: 1))
    }

    private var voiceCard: some View {
        VStack(alignment: .leading, spacing: 7) {
            sectionHeader("ГОЛОСОВОЕ УПРАВЛЕНИЕ", subtitle: "Голосовой модуль внутри робота")
            Text("Если в SU-03T1 загружена модель команд, робот распознаёт голос самостоятельно. iPhone и интернет для этого не нужны.")
                .font(.system(size: 12)).foregroundStyle(.white.opacity(0.62)).fixedSize(horizontal: false, vertical: true)
        }
        .padding(15).background(panel, in: RoundedRectangle(cornerRadius: 21))
        .overlay(RoundedRectangle(cornerRadius: 21).stroke(.white.opacity(0.07), lineWidth: 1))
    }

    private var footer: some View {
        VStack(alignment: .leading, spacing: 7) {
            Text(bridge.lastCommand).font(.system(size: 11, weight: .semibold)).foregroundStyle(teal)
            Text("BLUETOOTH SPP · 9600 БОД · ЧЕРЕЗ WI-FI МОСТ")
                .font(.system(size: 9, weight: .bold)).tracking(0.7).foregroundStyle(.white.opacity(0.38))
            Text("Компьютер должен быть включён и находиться в той же Wi-Fi сети. Одновременно не запускай Windows-пульт MANBO CONTROL.")
                .font(.system(size: 10)).foregroundStyle(.orange.opacity(0.85))
        }
        .frame(maxWidth: .infinity, alignment: .leading)
        .padding(15).background(panel, in: RoundedRectangle(cornerRadius: 18))
    }

    private func sectionHeader(_ title: String, subtitle: String) -> some View {
        VStack(alignment: .leading, spacing: 4) {
            Text(title).font(.system(size: 10, weight: .black)).tracking(1.2).foregroundStyle(teal)
            Text(subtitle).font(.system(size: 11)).foregroundStyle(.white.opacity(0.55))
        }
        .frame(maxWidth: .infinity, alignment: .leading)
    }

    private func actionButton(_ title: String, icon: String, code: Int) -> some View {
        Button { bridge.send(code, label: title) } label: {
            HStack(spacing: 8) {
                Image(systemName: icon).font(.system(size: 14, weight: .semibold)).foregroundStyle(teal)
                Text(title).font(.system(size: 11, weight: .bold)).lineLimit(1)
                Spacer(minLength: 0)
            }
            .padding(.horizontal, 11).frame(maxWidth: .infinity).frame(height: 47)
            .foregroundStyle(.white.opacity(0.9))
            .background(panel2, in: RoundedRectangle(cornerRadius: 13))
        }
    }
}

struct HoldCommandButton: View {
    let symbol: String
    let title: String
    let code: Int
    let send: (Int, String) -> Void
    @State private var isPressed = false
    private let accent = Color(red: 0.25, green: 0.88, blue: 0.76)

    var body: some View {
        VStack(spacing: 3) {
            Image(systemName: symbol).font(.system(size: 23, weight: .black))
            Text(title).font(.system(size: 9, weight: .heavy)).tracking(0.6)
        }
        .foregroundStyle(Color(red: 0.92, green: 0.97, blue: 1))
        .frame(maxWidth: .infinity).frame(height: 72)
        .background(isPressed ? accent.opacity(0.48) : Color(red: 0.085, green: 0.19, blue: 0.27), in: RoundedRectangle(cornerRadius: 16))
        .contentShape(RoundedRectangle(cornerRadius: 16))
        .gesture(
            DragGesture(minimumDistance: 0)
                .onChanged { _ in
                    guard !isPressed else { return }
                    isPressed = true
                    send(code, title)
                }
                .onEnded { _ in
                    guard isPressed else { return }
                    isPressed = false
                    send(0x31, "Отпускание движения / встать")
                }
        )
        .accessibilityElement()
        .accessibilityLabel(title)
    }
}
