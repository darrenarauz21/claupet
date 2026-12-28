# Contributing to Claupet

Thank you for taking the time to contribute to **Claupet**! 🐾  
Whether you are fixing a bug, adding support for a new AI CLI tool, creating a new pixel-art pet, or improving documentation, all contributions are welcome.

---

## 🚀 Quick Start (Development Environment)

### Prerequisites
- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0), 10.0.404 or later (pinned in `global.json`: earlier SDKs bundle a runtime with known vulnerabilities)
- Any supported AI CLI tool configured on your system (Claude Code, Gemini CLI, Codex CLI, GitHub Copilot CLI, OpenCode, etc.)
- Python 3 (optional, only required for building release packages)

### Setup & Run
```powershell
# Clone the repository
git clone [https://github.com/darrenarauz21/claupet.git](https://github.com/darrenarauz21/claupet.git)
cd claupet

# Run the app locally (Windows, Linux, macOS)
dotnet run --project Claupet.Avalonia

# Run tests (Windows)
dotnet test Claupet.Tests

# Build self-contained packages (optional)
python herramientas/empaquetar.py

```

## Which branch should I target?

Please open pull requests against **development**, not **main**. The **main** branch is for releases, and **development** is where new work lands first.

For the SDK, use the version pinned in `global.json` (see the prerequisites above). If the build fails on a fresh clone, check your installed .NET SDK version first, as an older SDK is a common cause.
