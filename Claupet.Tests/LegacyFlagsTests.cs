using System.Text.Json.Nodes;

namespace Claupet.Tests;

/// <summary>
/// Los flags de Claupet.exe pasaron al inglés. Lo que ya quedó guardado con el nombre de antes sigue funcionando: el hook
/// de permisos en el settings.json de Claude Code, la sección y el reinicio con que una versión anterior abre la nueva.
/// </summary>
public sealed class LegacyFlagsTests : IDisposable
{
    readonly TempDir _dir = new();
    const string Exe = @"C:\Apps\Claupet\Claupet.exe";

    public void Dispose() => _dir.Dispose();

    string SettingsWith(string command)
    {
        var root = new JsonObject
        {
            ["hooks"] = new JsonObject
            {
                ["PermissionRequest"] = new JsonArray(new JsonObject
                {
                    ["hooks"] = new JsonArray(new JsonObject { ["type"] = "command", ["command"] = command, ["timeout"] = 130 }),
                }),
            },
        };
        _dir.Write("settings.json", root.ToJsonString());
        return _dir.Path;
    }

    [Fact]
    public void ElHookDePermisosNuevoVaEnIngles()
    {
        Assert.Equal($"\"{Exe}\" --hook --permission", HookInstaller.ApprovalsCommand(Exe));
        Assert.Equal(HookInstaller.State.Installed, HookInstaller.ApprovalsStatus(SettingsWith(HookInstaller.ApprovalsCommand(Exe)), Exe));
    }

    [Fact]
    public void ElHookDePermisosDeAntesSigueInstalado()
    {
        // Lo instaló una versión anterior: no se pide configurarlo otra vez y la app lo sigue atendiendo.
        Assert.Equal(HookInstaller.State.Installed, HookInstaller.ApprovalsStatus(SettingsWith($"\"{Exe}\" --hook --permiso"), Exe));
        Assert.True(HookInstaller.IsApprovals(["--hook", "--permiso"]));
        Assert.True(HookInstaller.IsApprovals(["--hook", "--permission"]));
        Assert.False(HookInstaller.IsApprovals(["--hook"]));
    }

    [Fact]
    public void ElHookDeOtraRutaSigueDesactualizado()
    {
        Assert.Equal(HookInstaller.State.Outdated, HookInstaller.ApprovalsStatus(SettingsWith(@"""C:\Otra\Claupet.exe"" --hook --permiso"), Exe));
    }

    [Fact]
    public void LaSeccionYElReinicioAceptanLosDosNombres()
    {
        Assert.Equal("consumo", ConsoleLink.SectionIn(["--console", "--section=consumo"]));
        Assert.Equal("consumo", ConsoleLink.SectionIn(["--console", "--seccion=consumo"]));
        Assert.Null(ConsoleLink.SectionIn(["--console"]));
        Assert.True(ConsoleApp.IsRestart(["--console", "--restart"]));
        Assert.True(ConsoleApp.IsRestart(["--reiniciar"]));
        Assert.False(ConsoleApp.IsRestart(["--console"]));
    }
}
