using System.Diagnostics;

namespace Claupet.Tests;

/// <summary>
/// Los worktrees de sesión con rama de origen, los archivos locales que se copian (.worktreeinclude, settings.local.json y
/// skip-worktree), la preparación y la limpieza de los que ya cumplieron. Con repositorios de git de verdad.
/// </summary>
public sealed class WorktreesDeSesionTests
{
    [Fact]
    public void ElWorktreeincludeAceptaSoloRutasLiteralesDentroDelRepositorio()
    {
        var include = WorktreeFiles.ParseInclude("""
            # los locales
            .env
            ./config\app.local.json
            cache/

            *.log
            !no-esta
            /etc/passwd
            C:\Windows
            ../fuera
            a/./b
            .git/config
            sub/.GIT/x
            .env
            """);
        Assert.Equal([".env", "config/app.local.json", "cache"], include.Paths);
        Assert.Equal(["*.log", "!no-esta", "/etc/passwd", @"C:\Windows", "../fuera", "a/./b", ".git/config", "sub/.GIT/x"], include.Skipped);
    }

    [Fact]
    public void DeLsFilesSeTomanLosMarcadosConSkipWorktree()
    {
        var marked = WorktreeFiles.ParseSkipWorktree("H a.txt\nS config/app.json\r\ns sub/both.json\nh assumed.txt\nS \"con\\tcomillas\"\n");
        Assert.Equal(["config/app.json", "sub/both.json"], marked);
    }

    [Fact]
    public void LasRamasDeOrigenSonLasLocalesYLasDeOriginSinRepetirYLasDeSesionAlFinal()
    {
        var branches = SessionWorktrees.ParseSourceBranches("""
            refs/heads/sesion/20261110-180000
            refs/heads/desarrollo
            refs/remotes/origin/HEAD
            refs/remotes/origin/desarrollo
            refs/remotes/origin/feature/x
            refs/heads/main
            """);
        Assert.Equal(["desarrollo", "feature/x", "main", "sesion/20261110-180000"], branches);
    }

    [Fact]
    public async Task LaSesionEmpiezaDesdeLaRamaElegidaYRecuerdaDeDondeSalio()
    {
        using var dir = new TempDir();
        var repo = Repo(dir, "proyecto");
        Git(repo, "switch", "-q", "-c", "desarrollo");
        File.WriteAllText(Path.Combine(repo, "solo-en-desarrollo.txt"), "x");
        Commit(repo, "en desarrollo");
        Git(repo, "switch", "-q", "main");
        Assert.True(SessionWorktrees.HasBranch(repo, "desarrollo"));
        Assert.False(SessionWorktrees.HasBranch(repo, "no-existe"));

        var (path, error) = await SessionWorktrees.CreateAsync(repo, new DateTime(2026, 12, 7, 10, 0, 0), "desarrollo");
        Assert.Null(error);
        Assert.True(File.Exists(Path.Combine(path!, "solo-en-desarrollo.txt")));
        Assert.Equal("desarrollo", await SessionWorktrees.BaseOfAsync(repo, "sesion/20261207-100000"));
        Assert.Equal("main", GitBranch.Of(repo)); // la carpeta del proyecto no se tocó

        // No dejó nada propio: se compara con desarrollo (con main tendría un commit «de más») y se borra al cerrar.
        Assert.True(await SessionWorktrees.RemoveIfUnusedAsync(path!));
        Assert.False(Directory.Exists(path));
    }

    [Fact]
    public async Task ElWorktreeNuevoTraeLosArchivosLocalesQueGitNoTrae()
    {
        using var dir = new TempDir();
        var repo = Repo(dir, "proyecto");
        File.WriteAllText(Path.Combine(repo, ".gitignore"), ".env\nnode_cache/\n.claude/settings.local.json\nno-pedido.txt\n");
        File.WriteAllText(Path.Combine(repo, "config.json"), "{\"db\":\"repositorio\"}");
        File.WriteAllText(Path.Combine(repo, ".worktreeinclude"), ".env\nnode_cache\na.txt\nfalta.txt\n*.txt\n");
        Commit(repo, "ignorados y config");
        // Lo local, en la carpeta del proyecto.
        File.WriteAllText(Path.Combine(repo, ".env"), "CLAVE=local");
        dir.Write("proyecto/node_cache/sub/m.js", "m");
        dir.Write("proyecto/.claude/settings.local.json", "{}");
        File.WriteAllText(Path.Combine(repo, "no-pedido.txt"), "no va");
        File.WriteAllText(Path.Combine(repo, "config.json"), "{\"db\":\"local\"}");
        Git(repo, "update-index", "--skip-worktree", "config.json");

        var notes = new List<string>();
        var (path, error) = await SessionWorktrees.CreateAsync(repo, new DateTime(2026, 12, 7, 11, 0, 0), notes: notes);
        Assert.Null(error);
        Assert.Equal("CLAVE=local", File.ReadAllText(Path.Combine(path!, ".env")));
        Assert.Equal("m", File.ReadAllText(Path.Combine(path!, "node_cache", "sub", "m.js")));
        Assert.True(File.Exists(Path.Combine(path!, ".claude", "settings.local.json")));
        Assert.False(File.Exists(Path.Combine(path!, "no-pedido.txt"))); // ignorado, pero no está en .worktreeinclude
        Assert.Equal("a", File.ReadAllText(Path.Combine(path!, "a.txt"))); // del repositorio: no se pisa
        // El de skip-worktree llega con lo local y marcado: no sale como cambio.
        Assert.Equal("{\"db\":\"local\"}", File.ReadAllText(Path.Combine(path!, "config.json")));
        Assert.Contains("S config.json", (await GitRepo.RunAsync(path!, "ls-files", "-v"))!);
        Assert.Equal(0, (await GitStatus.ReadAsync(path!))!.Changed);
        Assert.Contains(notes, n => n.Contains("*.txt", StringComparison.Ordinal)); // la línea con comodín se avisó
        Git(repo, "worktree", "remove", "--force", path!);
    }

    [Fact]
    public void LaListaDeWorktreesSeLeeConSuRamaYSusMarcas()
    {
        var list = WorktreeCleanup.ParseList("""
            worktree C:/repo
            HEAD 1111111111111111111111111111111111111111
            branch refs/heads/main

            worktree C:/repo-sesion-1
            HEAD 2222222222222222222222222222222222222222
            branch refs/heads/sesion/1
            locked por algo

            worktree C:/repo-suelto
            HEAD 3333333333333333333333333333333333333333
            detached
            prunable gitdir file points to non-existent location

            """);
        Assert.Equal(3, list.Count);
        Assert.Equal("main", list[0].Branch);
        Assert.Equal(("sesion/1", true), (list[1].Branch, list[1].Locked));
        Assert.Null(list[2].Branch);
        Assert.True(list[2].Prunable);
    }

    [Fact]
    public async Task LaLimpiezaSoloBorraLoQueYaEstaEnSuBaseYSinCambios()
    {
        using var dir = new TempDir();
        var repo = Repo(dir, "proyecto");
        var listo = await Session(repo, 1);
        var conCambios = await Session(repo, 2);
        File.WriteAllText(Path.Combine(conCambios, "sin-commit.txt"), "x");
        var conCommits = await Session(repo, 3);
        File.WriteAllText(Path.Combine(conCommits, "nuevo.txt"), "x");
        Commit(conCommits, "trabajo sin fusionar");
        var abierto = await Session(repo, 4);
        var fusionado = await Session(repo, 5);
        File.WriteAllText(Path.Combine(fusionado, "fusionado.txt"), "x");
        Commit(fusionado, "trabajo fusionado");
        Git(repo, "merge", "-q", "--ff-only", "sesion/20261207-120005");

        var preview = await WorktreeCleanup.PreviewAsync(repo, path => SamePath(path, abierto), []);
        var removable = preview.Where(c => c.Removable).Select(c => c.Path).ToList();
        Assert.Equal(2, removable.Count);
        Assert.Contains(removable, p => SamePath(p, listo));
        Assert.Contains(removable, p => SamePath(p, fusionado));
        Assert.Equal(L.T("tiene {0} archivos con cambios sin commit", 1), Find(preview, conCambios).Skip);
        Assert.Equal(L.T("tiene commits que no están en {0}", "main"), Find(preview, conCommits).Skip);
        Assert.Equal(L.T("hay una pestaña abierta ahí"), Find(preview, abierto).Skip);
        Assert.DoesNotContain(preview, c => SamePath(c.Path, repo)); // el del proyecto nunca

        // Entre la vista previa y el borrado, a «listo» le aparece un cambio: se vuelve a revisar y ese se deja.
        File.WriteAllText(Path.Combine(listo, "de-ultimo-momento.txt"), "x");
        var report = await WorktreeCleanup.RunAsync(repo, preview, path => SamePath(path, abierto), []);
        Assert.True(SamePath(Assert.Single(report.Removed).Path, fusionado));
        var (item, why) = Assert.Single(report.Failed);
        Assert.True(SamePath(item.Path, listo));
        Assert.Equal(L.T("cambió desde la vista previa: {0}", L.T("tiene {0} archivos con cambios sin commit", 1)), why);
        Assert.Empty(report.KeptBranches);
        Assert.True(Directory.Exists(listo));
        Assert.False(Directory.Exists(fusionado));
        Assert.True(Directory.Exists(conCambios));
        Assert.Null(await GitRepo.RunAsync(repo, "rev-parse", "--verify", "--quiet", "sesion/20261207-120005"));
        Assert.NotNull(await GitRepo.RunAsync(repo, "rev-parse", "--verify", "--quiet", "sesion/20261207-120003"));
    }

    [Fact]
    public async Task SoloSeLimpiaLoQueCreoClaupetYNuncaUnaRamaQueEsBaseDeOtra()
    {
        using var dir = new TempDir();
        var repo = Repo(dir, "proyecto");
        // Una rama de larga vida, ancestro de main, con su worktree hecho a mano: no es de Claupet y no se toca.
        Git(repo, "branch", "desarrollo", "HEAD");
        File.WriteAllText(Path.Combine(repo, "b.txt"), "b");
        Commit(repo, "main avanza");
        var aMano = dir["proyecto-desarrollo"];
        Git(repo, "worktree", "add", "-q", aMano, "desarrollo");
        // Una sesión que es la base de otra (la segunda salió de la rama de la primera).
        var primera = await Session(repo, 1);
        var (segunda, error) = await SessionWorktrees.CreateAsync(repo, new DateTime(2026, 12, 7, 12, 30, 0), "sesion/20261207-120001");
        Assert.Null(error);

        var preview = await WorktreeCleanup.PreviewAsync(repo, _ => false, []);
        Assert.Equal(L.T("no lo creó Claupet"), Find(preview, aMano).Skip);
        Assert.Equal(L.T("es la base de otra rama"), Find(preview, primera).Skip);
        Assert.True(Find(preview, segunda!).Removable);
        Assert.Equal("sesion/20261207-120001", Find(preview, segunda!).Base);

        var report = await WorktreeCleanup.RunAsync(repo, preview, _ => false, []);
        Assert.Single(report.Removed);
        Assert.True(Directory.Exists(aMano));
        Assert.NotNull(await GitRepo.RunAsync(repo, "rev-parse", "--verify", "--quiet", "desarrollo"));
        var bases = WorktreeCleanup.ParseBases("branch.sesion/1.claupetbase development\nbranch.Feature/X.y.claupetbase main\nbranch.x.remote origin\n");
        Assert.Equal([("Feature/X.y", "main"), ("sesion/1", "development")], bases.OrderBy(b => b.Key, StringComparer.Ordinal).Select(b => (b.Key, b.Value)));
    }

    [Fact]
    public async Task NoSeLimpiaUnWorktreeConArchivosLocalesQueSePerderian()
    {
        using var dir = new TempDir();
        var repo = Repo(dir, "proyecto");
        File.WriteAllText(Path.Combine(repo, ".gitignore"), ".env\nbin/\n");
        File.WriteAllText(Path.Combine(repo, ".worktreeinclude"), ".env\n");
        File.WriteAllText(Path.Combine(repo, "config.json"), "repositorio");
        Commit(repo, "ignorados");
        File.WriteAllText(Path.Combine(repo, ".env"), "CLAVE=local");
        File.WriteAllText(Path.Combine(repo, "config.json"), "local");
        Git(repo, "update-index", "--skip-worktree", "config.json");
        dir.Write("proyecto/bin/app.dll", "del proyecto");
        var wt = await Session(repo, 1);

        // Las copias sin cambios no cuentan; una carpeta de compilación entera ignorada tampoco, aunque sea distinta.
        dir.Write("proyecto-sesion-20261207-120001/bin/app.dll", "compilado en la sesión");
        Assert.Equal(0, await WorktreeFiles.AtRiskAsync(repo, wt));
        Assert.True(Assert.Single(await WorktreeCleanup.PreviewAsync(repo, _ => false, [])).Removable);

        // Lo local que cambió en la sesión sí: el .env (pedido en .worktreeinclude) y el de skip-worktree.
        File.WriteAllText(Path.Combine(wt, ".env"), "CLAVE=otra");
        File.WriteAllText(Path.Combine(wt, "config.json"), "cambiado en la sesión");
        Assert.Equal(2, await WorktreeFiles.AtRiskAsync(repo, wt));
        Assert.Equal(L.T("tiene {0} archivos locales que se perderían", 2), Assert.Single(await WorktreeCleanup.PreviewAsync(repo, _ => false, [])).Skip);
    }

    [Fact]
    public async Task LaRamaDeOrigenTieneQueSerUnNombreValido()
    {
        using var dir = new TempDir();
        var repo = Repo(dir, "proyecto");
        foreach (var bad in new[] { "-x", "--upload-pack=algo", "a..b", "con espacio" })
        {
            var (path, error) = await SessionWorktrees.CreateAsync(repo, new DateTime(2026, 12, 7, 14, 0, 0), bad);
            Assert.Null(path);
            Assert.Equal(L.T("«{0}» no es un nombre de rama válido.", bad), error);
        }
        Assert.True(await SessionWorktrees.IsBranchNameAsync(repo, "feature/x"));
    }

    [Fact]
    public async Task NoSeCopiaNadaQueSeaUnEnlace()
    {
        if (!OperatingSystem.IsWindows()) return; // la junction se arma con mklink
        using var dir = new TempDir();
        var repo = Repo(dir, "proyecto");
        File.WriteAllText(Path.Combine(repo, ".gitignore"), "cache\n");
        File.WriteAllText(Path.Combine(repo, ".worktreeinclude"), "cache\n");
        Commit(repo, "include");
        dir.Write("afuera/secreto.txt", "x");
        Run("cmd", "/c", "mklink", "/J", Path.Combine(repo, "cache"), dir["afuera"]);
        var notes = new List<string>();
        var (path, _) = await SessionWorktrees.CreateAsync(repo, new DateTime(2026, 12, 7, 15, 0, 0), notes: notes);
        Assert.False(Directory.Exists(Path.Combine(path!, "cache")));
        Assert.Contains(L.T("No se copió «{0}»: es un enlace o pasa por uno.", "cache"), notes);
    }

    [Fact]
    public void UnaCarpetaVaciaNoEstaDentroDeNinguna()
    {
        Assert.False(TerminalPane.Inside("", @"C:\x"));
        Assert.False(TerminalPane.Inside(@"C:\x", " "));
        Assert.True(TerminalPane.Inside(Path.Combine(Path.GetTempPath(), "a", "b"), Path.Combine(Path.GetTempPath(), "a")));
        Assert.False(TerminalPane.Inside(Path.Combine(Path.GetTempPath(), "ab"), Path.Combine(Path.GetTempPath(), "a")));
    }

    [Fact]
    public async Task SiSuBaseNoEstaEnOriginLaRamaQueda()
    {
        using var dir = new TempDir();
        var repo = Repo(dir, "proyecto");
        Git(repo, "branch", "desarrollo");
        var (path, _) = await SessionWorktrees.CreateAsync(repo, new DateTime(2026, 12, 7, 13, 0, 0), "desarrollo");
        File.WriteAllText(Path.Combine(path!, "x.txt"), "x");
        Commit(path!, "en la sesión");
        Git(repo, "branch", "-f", "desarrollo", "sesion/20261207-130000"); // ya está en desarrollo, no en main

        var preview = await WorktreeCleanup.PreviewAsync(repo, _ => false, []);
        Assert.Equal("desarrollo", Assert.Single(preview).Base);
        var report = await WorktreeCleanup.RunAsync(repo, preview, _ => false, []);
        Assert.Single(report.Removed);
        // git branch -d no la borra (no está en main, la rama de la carpeta) y desarrollo no está en origin: queda.
        Assert.Equal("sesion/20261207-130000", Assert.Single(report.KeptBranches).Branch);
        Assert.NotNull(await GitRepo.RunAsync(repo, "rev-parse", "--verify", "--quiet", "sesion/20261207-130000"));
    }

    [Fact]
    public void LaPreparacionCorreConElShellDeLaTerminalYSeCortaAlPrimerError()
    {
        var pwsh = new ShellChoice(ShellKind.PowerShell, "PowerShell", "pwsh");
        var args = WorktreeSetup.Arguments(pwsh, "pnpm install # deps\n\n# un comentario\ndotnet restore", "C:/w");
        Assert.Equal(["-NoLogo", "-NonInteractive", "-EncodedCommand"], args.Take(3));
        var script = System.Text.Encoding.Unicode.GetString(Convert.FromBase64String(args[3]));
        Assert.Equal(WorktreeSetup.PowerShellScript("pnpm install # deps\n\n# un comentario\ndotnet restore"), script);
        // Cada línea en su try, con la llave en otra línea (el comentario del final no se la come) y su código de salida.
        Assert.Equal(2, script.Split("try {\n").Length - 1);
        Assert.Contains("try {\npnpm install # deps\n}", script, StringComparison.Ordinal);
        Assert.Contains("if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }", script, StringComparison.Ordinal);
        Assert.DoesNotContain("un comentario", script, StringComparison.Ordinal);
        Assert.Equal(["-lc", "set -e\npnpm install"], WorktreeSetup.Arguments(new ShellChoice(ShellKind.Bash, "bash", "bash"), "pnpm install", "/w"));
        Assert.Equal(["-d", "Ubuntu", "--cd", "C:/w", "-e", "bash", "-lc", "set -e\npnpm install"],
            WorktreeSetup.Arguments(new ShellChoice(ShellKind.Wsl, "WSL", "wsl.exe", "Ubuntu"), "pnpm install", "C:/w"));
        // Sin distribución, sin -d (no un -d vacío).
        Assert.Equal(["--cd", "C:/w", "-e", "bash", "-lc", "set -e\npnpm install"],
            WorktreeSetup.Arguments(new ShellChoice(ShellKind.Wsl, "WSL", "wsl.exe"), "pnpm install", "C:/w"));
    }

    /// <summary>Windows PowerShell 5.1 y PowerShell 7, los que haya en este equipo.</summary>
    static IEnumerable<ShellChoice> PowerShells()
    {
        var classic = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "WindowsPowerShell", "v1.0", "powershell.exe");
        if (OperatingSystem.IsWindows() && File.Exists(classic)) yield return new ShellChoice(ShellKind.PowerShell, "Windows PowerShell", classic);
        if (Shells.Available().FirstOrDefault(s => s.Kind == ShellKind.PowerShell && !string.Equals(s.Program, classic, StringComparison.OrdinalIgnoreCase)) is { } seven)
            yield return seven;
    }

    [Fact]
    public async Task EnCualquierPowerShellSeCortaEnElPrimerPasoQueFalla()
    {
        foreach (var shell in PowerShells())
        {
            using var dir = new TempDir();
            // Un programa que sale con error a mitad: no sigue, y el código es el del programa.
            var native = await WorktreeSetup.RunAsync(shell, dir.Path, "cmd /c exit 5\nSet-Content hecho.txt x", TimeSpan.FromMinutes(1));
            Assert.False(native.Ok, shell.Label);
            Assert.Equal(5, native.ExitCode);
            Assert.False(File.Exists(dir["hecho.txt"]), shell.Label);
            // Un error de PowerShell (un archivo que no está): tampoco sigue.
            var cmdlet = await WorktreeSetup.RunAsync(shell, dir.Path, "Get-Item no-existe-xyz\nSet-Content hecho.txt x", TimeSpan.FromMinutes(1));
            Assert.False(cmdlet.Ok, shell.Label);
            Assert.False(File.Exists(dir["hecho.txt"]), shell.Label);
            // Todo bien, con comillas y $ que llegan tal cual.
            var ok = await WorktreeSetup.RunAsync(shell, dir.Path, "$texto = \"con 'comillas'\"\nSet-Content hecho.txt $texto", TimeSpan.FromMinutes(1));
            Assert.True(ok.Ok, shell.Label + ": " + ok.Output);
            Assert.Equal("con 'comillas'", File.ReadAllText(dir["hecho.txt"]).Trim());
        }
    }

    [Fact]
    public async Task LoQueLaPreparacionDejaCorriendoNoLaCuelgaYSeDetiene()
    {
        if (!OperatingSystem.IsWindows() || PowerShells().FirstOrDefault() is not { } shell) return;
        using var dir = new TempDir();
        // ping en segundo plano hereda la salida y dura un minuto: la preparación no debe esperarlo.
        var watch = Stopwatch.StartNew();
        var result = await WorktreeSetup.RunAsync(shell, dir.Path, "cmd /c \"start /b ping -n 60 127.0.0.1 > NUL\"\nWrite-Output listo", TimeSpan.FromMinutes(2));
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(30), watch.Elapsed.ToString());
        Assert.True(result.Ok, result.Output);
        Assert.Contains("listo", result.Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task LaPreparacionDiceSiSalioBienYMuestraLaSalidaSiFalla()
    {
        // Con el shell que haya en este equipo (PowerShell o bash); sin ninguno, no hay qué probar.
        if (Shells.Available().FirstOrDefault(s => s.Kind is ShellKind.PowerShell or ShellKind.Bash or ShellKind.Zsh) is not { } shell) return;
        using var dir = new TempDir();
        var folder = dir["wt"];
        Directory.CreateDirectory(folder);
        var ok = await WorktreeSetup.RunAsync(shell, folder, "echo listo > hecho.txt", TimeSpan.FromMinutes(1));
        Assert.True(ok.Ok, ok.Output);
        Assert.True(File.Exists(Path.Combine(folder, "hecho.txt")));

        var bad = await WorktreeSetup.RunAsync(shell, folder, "echo antes-del-error\nexit 3\necho no-llega", TimeSpan.FromMinutes(1));
        Assert.False(bad.Ok);
        Assert.Equal(3, bad.ExitCode);
        Assert.Contains("antes-del-error", bad.Output, StringComparison.Ordinal);
        Assert.DoesNotContain("no-llega", bad.Output, StringComparison.Ordinal);
    }

    static CleanupCandidate Find(IEnumerable<CleanupCandidate> list, string path) => list.Single(c => SamePath(c.Path, path));

    static async Task<string> Session(string repo, int n)
    {
        var (path, error) = await SessionWorktrees.CreateAsync(repo, new DateTime(2026, 12, 7, 12, 0, n));
        Assert.Null(error);
        return path!;
    }

    static bool SamePath(string a, string b) =>
        string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(a)), Path.TrimEndingDirectorySeparator(Path.GetFullPath(b)), StringComparison.OrdinalIgnoreCase);

    static string Repo(TempDir dir, string name)
    {
        var repo = dir[name];
        Directory.CreateDirectory(repo);
        Git(repo, "init", "-q", "-b", "main");
        File.WriteAllText(Path.Combine(repo, "a.txt"), "a");
        Commit(repo, "inicio");
        return repo;
    }

    static void Commit(string folder, string message)
    {
        Git(folder, "add", ".");
        Git(folder, "-c", "user.email=p@p", "-c", "user.name=p", "commit", "-q", "-m", message);
    }

    static void Run(string program, params string[] args)
    {
        var start = new ProcessStartInfo(program) { RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var arg in args) start.ArgumentList.Add(arg);
        using var process = Process.Start(start)!;
        process.WaitForExit();
        Assert.Equal(0, process.ExitCode);
    }

    static void Git(string folder, params string[] args)
    {
        var start = new ProcessStartInfo("git") { WorkingDirectory = folder, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var arg in args) start.ArgumentList.Add(arg);
        using var process = Process.Start(start)!;
        process.WaitForExit();
        Assert.Equal(0, process.ExitCode);
    }
}
