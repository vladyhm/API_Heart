using System.Reflection;
using Mantarraya.Auth.Api.Models.Turnno;
using Mantarraya.Auth.Api.Services;

internal static class LicenseOcrParserTests
{
    public static IEnumerable<(string Name, Action Test)> All =>
    [
        ("SPEC005 Michoacan front preserves permanent validity", Michoacan),
        ("SPEC005 Guerrero keeps full name without splitting identity", Guerrero),
        ("SPEC005 license fields distinguish absent illegible and ambiguous", Uncertain),
        ("SPEC005 unsupported document exposes no extracted identity", Unsupported),
        ("SPEC005 INE birth inferred from CURP requires explicit review", Inferred),
        ("SPEC005 license preserves name accents and flags contradictory validity", AccentsAndValidity)
    ];
    private static OcrIneResponse Parse(string text, string type)
    {
        var parserType = typeof(IneOcrParser).Assembly.GetType("Mantarraya.Auth.Api.Services.LicenseOcrParsers")
            ?? throw new Exception("License parsers not implemented");
        return (OcrIneResponse)parserType.GetMethod("Parse")!.Invoke(null, [text, type])!;
    }
    private static T Field<T>(OcrIneResponse response, string property) =>
        (T)(response.GetType().GetProperty(property)?.GetValue(response) ?? throw new Exception($"Missing {property}"));
    private const string Mich = "GOBIERNO DE MICHOACÁN\nSECRETARÍA DE SEGURIDAD PÚBLICA\nLICENCIA PARA CONDUCIR\nCURP TEST900101HDFABC09\nAPELLIDO PATERNO\nPRUEBA\nAPELLIDO MATERNO\nSINTETICA\nNOMBRE(S)\nPERSONA\nFECHA DE NACIMIENTO\n01 | ENE | 1990\nFECHA DE EXPEDICIÓN\n12 | FEB | 2026\nFECHA DE VENCIMIENTO\nPERMANENTE\nTIPO DE LICENCIA\nA\nNÚMERO DE LICENCIA\nDEMO0001\nAUTOMOVILISTA";
    private const string Guer = "ESTADOS UNIDOS MEXICANOS\nGOBIERNO DEL ESTADO DE GUERRERO\nLA UNIÓN DE ISIDORO MONTES DE OCA\nLICENCIA DE CONDUCIR\nPERSONA DE PRUEBA\nEXPEDICIÓN: 28/06/2024\nVENCIMIENTO: 28/06/2029\nDEMO-0001\nCHOFER";
    private static void Michoacan()
    {
        var r = Parse(Mich, "LICENCIA_MICHOACAN_REFERENCIA");
        Check(r.Nombre == "PERSONA" && r.PrimerApellido == "PRUEBA" && r.FechaNacimiento == "1990-01-01", "Label extraction failed");
        Check(Field<string>(r, "VigenciaTipo") == "PERMANENTE" && r.GetType().GetProperty("FechaVencimiento")!.GetValue(r) is null, "Fictitious permanent date");
        Check(Field<string>(r, "FechaExpedicion") == "2026-02-12", "Textual month failed");
        var inline = Parse(Mich.Replace("FECHA DE VENCIMIENTO\nPERMANENTE", "FECHA DE VENCIMIENTO PERMANENTE"), "LICENCIA_MICHOACAN_REFERENCIA");
        Check(Field<string>(inline,"VigenciaTipo")=="PERMANENTE", "Inline permanent validity lost");
    }
    private static void Guerrero()
    {
        var r = Parse(Guer, "LICENCIA_GUERRERO_LA_UNION_REFERENCIA");
        Check(Field<string>(r, "NombreCompleto") == "PERSONA DE PRUEBA" && r.Nombre is null && r.PrimerApellido is null && r.Curp is null, "Name split/invention");
        Check(r.RequiereRevision && r.CamposFaltantes.Contains("curp"), "Missing review");
    }
    private static void Uncertain()
    {
        var r = Parse(Mich.Replace("TEST900101HDFABC09", "???").Replace("12 | FEB | 2026", "12 | FEB | 2026\n13 | FEB | 2026"), "LICENCIA_MICHOACAN_REFERENCIA");
        var states = Field<IReadOnlyDictionary<string, string>>(r, "EstadoCampos");
        Check(states["curp"] == "ILEGIBLE" && states["fechaExpedicion"] == "AMBIGUO" && r.RequiereRevision, "Uncertainty lost");
    }
    private static void Unsupported()
    {
        var r = Parse("LICENCIA OTRO ESTADO\nPERSONA", "LICENCIA_MICHOACAN_REFERENCIA");
        Check(Field<string>(r, "EstadoDocumento") == "NO_SOPORTADO" && r.Nombre is null, "Unsupported format admitted");
    }
    private static void Inferred()
    {
        var r = new IneOcrParser().Parse("NOMBRE\nPRUEBA\nSINTETICA\nPERSONA\nCURP TEST900101HDFABC09");
        Check(r.FechaNacimiento == "1990-01-01" && r.RequiereRevision && Field<IReadOnlyDictionary<string,string>>(r,"EstadoCampos")["fechaNacimiento"] == "INFERIDO", "Inference presented as read");
    }
    private static void AccentsAndValidity()
    {
        var r = Parse(Mich.Replace("PERSONA", "MARÍA PEÑA").Replace("PERMANENTE", "PERMANENTE\n01/01/2029"), "LICENCIA_MICHOACAN_REFERENCIA");
        Check(r.Nombre == "MARÍA PEÑA", "Name accents lost");
        Check(r.RequiereRevision && Field<IReadOnlyDictionary<string,string>>(r,"EstadoCampos")["vigenciaTipo"]=="AMBIGUO", "Contradictory validity confirmed");
    }
    private static void Check(bool ok, string message) { if (!ok) throw new Exception(message); }
}
