import SwiftUI

// 云同步登录 —— 对应 Windows 端 Views/LoginWindow.cs。
//
// 后台只有一条 sync.login 命令：新账号首次登录即注册（服务器开启邀请时需带邀请码），
// 所以这里把「注册」也走同一个调用，只是多带一个邀请码。

struct LoginView: View {
    @ObservedObject var client: DayBarClient
    var onDone: () -> Void

    @State private var serverUrl = "https://api.wpthere.top"
    @State private var email = ""
    @State private var password = ""
    @State private var inviteCode = ""
    @State private var errorText = ""
    @State private var busy = false
    @FocusState private var emailFocused: Bool

    var body: some View {
        VStack(alignment: .leading, spacing: 0) {
            header
            Divider().overlay(Palette.line)
            ScrollView {
                VStack(alignment: .leading, spacing: 12) {
                    field("服务器地址") {
                        TextField("https://你的服务器地址", text: $serverUrl)
                            .textFieldStyle(.roundedBorder)
                            .font(.system(size: 12.5))
                            .onSubmit { submit(register: false) }
                    }
                    field("邮箱") {
                        TextField("you@example.com", text: $email)
                            .textFieldStyle(.roundedBorder)
                            .font(.system(size: 12.5))
                            .focused($emailFocused)
                            .onSubmit { submit(register: false) }
                    }
                    field("密码（至少 8 位）") {
                        SecureField("至少 8 位", text: $password)
                            .textFieldStyle(.roundedBorder)
                            .font(.system(size: 12.5))
                            .onSubmit { submit(register: false) }
                    }
                    field("邀请码（可选）") {
                        VStack(alignment: .leading, spacing: 4) {
                            TextField("服务器开启邀请时填写", text: $inviteCode)
                                .textFieldStyle(.roundedBorder)
                                .font(.system(size: 12.5))
                                .onSubmit { submit(register: false) }
                            Text("首次登录新账号即注册；服务器关闭邀请时留空即可。")
                                .font(.system(size: 10.5))
                                .foregroundStyle(Palette.text3)
                        }
                    }

                    if !errorText.isEmpty {
                        Text(errorText)
                            .font(.system(size: 11))
                            .foregroundStyle(Palette.red)
                            .fixedSize(horizontal: false, vertical: true)
                    }

                    Text("任务与偏好经你自己的服务器同步；本地始终保留完整数据，不登录则完全本地使用。")
                        .font(.system(size: 10.5))
                        .foregroundStyle(Palette.text3)
                        .fixedSize(horizontal: false, vertical: true)
                }
                .padding(20)
            }
            Divider().overlay(Palette.line)
            footer
        }
        .frame(minWidth: 460, idealWidth: 480, minHeight: 440)
        .background(Palette.bg)
        .onAppear { emailFocused = true }
        .onExitCommand { onDone() }
    }

    // MARK: 片段

    private var header: some View {
        VStack(alignment: .leading, spacing: 4) {
            Text("登录云同步")
                .font(.system(size: 16, weight: .semibold))
                .foregroundStyle(Palette.text)
            Text("多台电脑之间同步任务与账号级偏好。")
                .font(.system(size: 11))
                .foregroundStyle(Palette.text3)
        }
        .frame(maxWidth: .infinity, alignment: .leading)
        .padding(.horizontal, 20)
        .padding(.vertical, 14)
    }

    private var footer: some View {
        HStack(spacing: 8) {
            if busy {
                ProgressView()
                    .controlSize(.small)
            }
            Spacer(minLength: 8)
            plainButton("注册", primary: false) { submit(register: true) }
            plainButton("登录", primary: true) { submit(register: false) }
        }
        .padding(.horizontal, 20)
        .padding(.vertical, 12)
    }

    private func field<C: View>(_ label: String, @ViewBuilder content: () -> C) -> some View {
        VStack(alignment: .leading, spacing: 4) {
            Text(label)
                .font(.system(size: 11))
                .foregroundStyle(Palette.text2)
            content()
        }
    }

    private func plainButton(_ label: String, primary: Bool, action: @escaping () -> Void) -> some View {
        Button(action: action) {
            Text(label)
                .font(.system(size: 12, weight: primary ? .semibold : .regular))
                .foregroundStyle(primary ? Color.white : Palette.text2)
                .padding(.horizontal, 18)
                .padding(.vertical, 6)
                .background(
                    RoundedRectangle(cornerRadius: 8)
                        .fill(primary ? Palette.accent : Palette.card)
                )
                .overlay(
                    RoundedRectangle(cornerRadius: 8)
                        .stroke(primary ? Color.clear : Palette.line, lineWidth: 1)
                )
        }
        .buttonStyle(.plain)
        .disabled(busy)
        .opacity(busy ? 0.6 : 1)
    }

    // MARK: 提交

    private func submit(register: Bool) {
        guard !busy else { return }
        let server = serverUrl.trimmingCharacters(in: .whitespacesAndNewlines)
        let account = email.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !server.isEmpty, account.contains("@") else {
            errorText = "请填写服务器地址和邮箱。"
            emailFocused = true
            return
        }
        guard password.count >= 8 else {
            errorText = "密码至少 8 位。"
            return
        }

        let invite = inviteCode.trimmingCharacters(in: .whitespacesAndNewlines)
        busy = true
        errorText = ""
        Task {
            do {
                try await client.login(
                    serverUrl: server,
                    email: account,
                    password: password,
                    inviteCode: invite.isEmpty ? nil : invite
                )
                await client.reloadSync()
                busy = false
                onDone()
            } catch {
                busy = false
                let message = client.lastError ?? error.localizedDescription
                errorText = register ? "注册失败：\(message)" : "登录失败：\(message)"
            }
        }
    }
}
