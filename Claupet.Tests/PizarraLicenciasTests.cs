namespace Claupet.Tests;

/// <summary>
/// Las licencias de las fuentes de la pizarra: van dentro de la app (canvas/pizarra/LICENCIAS-FUENTES.txt), nombran cada
/// fuente que trae la página y se dejan al lado de LICENCIAS.txt.
/// </summary>
public class PizarraLicenciasTests
{
    const string Prefix = "canvas/pizarra/";
    const string LicenseResource = Prefix + "LICENCIAS-FUENTES.txt";

    static string ReadLicenses()
    {
        using var resource = typeof(CanvasPane).Assembly.GetManifestResourceStream(LicenseResource);
        Assert.NotNull(resource);
        using var reader = new StreamReader(resource);
        return reader.ReadToEnd();
    }

    /// <summary>Lo que viene después de canvas/pizarra/, partido por carpetas (el nombre lleva «/» o «\», según dónde se compiló).</summary>
    static List<string[]> PageResources() =>
    [
        .. typeof(CanvasPane).Assembly.GetManifestResourceNames()
            .Where(n => n.StartsWith(Prefix, StringComparison.Ordinal))
            .Select(n => n[Prefix.Length..].Split('/', '\\')),
    ];

    [Fact]
    public void Las_licencias_de_las_fuentes_van_dentro_de_la_app_con_la_OFL_y_el_MIT()
    {
        var text = ReadLicenses();
        Assert.Contains("SIL OPEN FONT LICENSE Version 1.1 - 26 February 2007", text);
        Assert.Contains("PERMISSION & CONDITIONS", text);
        Assert.Contains("MIT License", text);
        Assert.Contains("Copyright (c) 2018 Shannon Miwa", text);
        Assert.Contains("Permission is hereby granted, free of charge, to any person obtaining a copy", text);
    }

    [Fact]
    public void Liberation_lleva_su_acuerdo_con_la_excepcion_y_la_GPL_v2_completa_y_Cascadia_su_aviso_OFL()
    {
        var text = ReadLicenses().ReplaceLineEndings("\n");
        // El acuerdo de Liberation 1.x y su excepción para las fuentes incrustadas en documentos.
        Assert.Contains("LICENSE AGREEMENT AND LIMITED PRODUCT WARRANTY\nLIBERATION FONT SOFTWARE", text);
        Assert.Contains("(a) As a special exception, if you create a document which uses this font, and embed this font or unaltered portions of this font into the document", text);
        // La GPL v2 entera: del título al final de sus términos y su apéndice.
        Assert.Contains("GNU GENERAL PUBLIC LICENSE\n                       Version 2, June 1991", text);
        Assert.Contains("END OF TERMS AND CONDITIONS", text);
        Assert.EndsWith("Public License instead of this License.\n", text);
        // Cascadia Code, con el aviso de su repositorio.
        Assert.Contains("Copyright (c) 2019 - Present, Microsoft Corporation,\nwith Reserved Font Name Cascadia Code.", text);
    }

    [Fact]
    public void Cada_fuente_de_la_pizarra_tiene_su_aviso()
    {
        var text = ReadLicenses();
        var resources = PageResources();

        // Cada carpeta de fonts/: si un Excalidraw nuevo trae otra fuente, esta prueba pide su licencia.
        var folders = resources.Where(p => p.Length > 2 && p[0] == "fonts").Select(p => p[1]).Distinct().ToList();
        Assert.NotEmpty(folders);
        foreach (var folder in folders) Assert.Contains($"(fonts/{folder}", text);

        // Las fuentes sueltas al lado de pizarra.js (hoy, las Assistant-*.woff2): por su familia.
        var loose = resources.Where(p => p.Length == 1 && p[0].EndsWith(".woff2", StringComparison.OrdinalIgnoreCase)).Select(p => p[0].Split('-')[0]).Distinct();
        foreach (var family in loose) Assert.Contains($"{family}-*.woff2", text);

        // El titular de cada fuente, tal como viene en su tabla «name».
        Assert.Contains("Copyright (c) 2024 by Excalidraw.", text);
        Assert.Contains("Copyright (c) 2011 by Your Own Font Foundry.", text);
        Assert.Contains("Copyright 2014 The Nunito Project Authors", text);
        Assert.Contains("with Reserved Font Names \"Lilita One\"", text);
        Assert.Contains("Microsoft Corporation", text);
        Assert.Contains("Copyright 2020 The Assistant Project Authors", text);
        Assert.Contains("Ascender Corporation", text);
    }

    [Fact]
    public void Las_licencias_de_las_fuentes_quedan_al_lado_de_la_pizarra()
    {
        using var dir = new TempDir();
        Assert.True(CanvasPane.BoardFilesIn(dir.Path));
        var folder = Path.Combine(dir.Path, CanvasExport.BoardFolder);
        Assert.True(File.Exists(Path.Combine(folder, "LICENCIAS.txt")));
        var file = Path.Combine(folder, "LICENCIAS-FUENTES.txt");
        Assert.True(File.Exists(file));
        Assert.Equal(ReadLicenses(), File.ReadAllText(file));
    }
}
