using Mantarraya.Auth.Api.Services;
using System.Reflection;
using System.Text.Json;

internal static class LicenseLayoutTests
{
    public static IEnumerable<(string Name, Action Test)> All => new[]
    {
        ("Michoacan geometry associates shuffled column values without inventing identity", (Action)Layout),
        ("Michoacan ambiguous geometry requires review instead of selecting a value", (Action)Ambiguous),
        ("Guerrero reflected title retains strict municipality and unsplit name", (Action)Guerrero)
    };
    private static JsonDocument Fixture(bool ambiguous)
    {
        object Line(string content, double x, double y, double width = 100) => new { content, polygon = new[] { x, y, x + width, y, x + width, y + 20, x, y + 20 } };
        var lines = new List<object>
        {
            Line("GOBIERNO DE MICHOACAN",0,0), Line("SECRETARIA DE SEGURIDAD PUBLICA",0,25), Line("LICENCIA PARA CONDUCIR",0,50),
            Line("SINTETICA",100,130), Line("A",400,95), Line("APELLIDO MATERNO",100,100), Line("TIPO DE LICENCIA",300,65),
            Line("APELLIDO PATERNO",100,200)
        };
        if (ambiguous) lines.Add(Line("PRUEBA",150,131));
        return JsonDocument.Parse(JsonSerializer.Serialize(new { pages = new[] { new { lines } } }));
    }
    private static string Extract(JsonDocument document) => (string)typeof(DocumentIntelligenceService)
        .GetMethod("ExtractReadText", BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, new object[] { document.RootElement })!;
    private static void Layout()
    {
        using var doc = Fixture(false);
        var result = LicenseOcrParsers.Parse(Extract(doc), LicenseOcrParsers.Michoacan);
        Check(result.SegundoApellido == "SINTETICA" && result.TipoLicencia == "A", "Geometry pairing");
        Check(result.Nombre is null && result.Curp is null && result.RequiereRevision, "No missing identity invented");
    }
    private static void Ambiguous()
    {
        using var doc = Fixture(true);
        var result = LicenseOcrParsers.Parse(Extract(doc), LicenseOcrParsers.Michoacan);
        Check(result.SegundoApellido is null && result.EstadoCampos["segundoApellido"] == "AMBIGUO" && result.RequiereRevision, "Ambiguous value confirmed");
    }
    private static void Guerrero()
    {
        const string text = "GOBIERNO DEL ESTADO DE GUERRERO\nLA UNION DE ISIDORO MONTES DE OCA\nLICENCIA DE CONDUC\nPERSONA SINTETICA\nEXPEDICION: 01/01/2024\nVENCIMIENTO: 01/01/2029\nDEMO-0001\nCHOFER";
        var result = LicenseOcrParsers.Parse(text, LicenseOcrParsers.Guerrero);
        Check(result.NombreCompleto == "PERSONA SINTETICA" && result.Nombre is null && result.RequiereRevision, "Unsplit reflected title");
        Check(LicenseOcrParsers.Parse(text.Replace("LA UNION DE ISIDORO MONTES DE OCA", "OTRO MUNICIPIO"), LicenseOcrParsers.Guerrero).EstadoDocumento == "NO_SOPORTADO", "Support broadened to other municipality");
    }
    private static void Check(bool condition, string label) { if (!condition) throw new Exception(label); }
}
