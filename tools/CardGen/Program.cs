// Renders every employee's latest issued card to PNG+PDF (same path as
// CardService.ExportCard with no photo) and records the outputs on the issue.
// Used to seed realistic card files for screenshot runs on a temp data dir.
// Usage: CardGen <idcard.db> <outputDir>
using IDForge.Core;
using IDForge.Core.Data;

if (args.Length < 2) { Console.Error.WriteLine("usage: CardGen <db> <outDir>"); return 2; }
var db = Path.GetFullPath(args[0]);
var outDir = Path.GetFullPath(args[1]);
Directory.CreateDirectory(outDir);

using var store = new CardStore(db);
foreach (var emp in store.AllEmployees())
{
    var issue = store.LatestIssue(emp.Id);
    if (issue == null) continue;
    var validUntil = Validity.CalculateValidUntil(issue.PrintDate, emp.ContractType);
    using var card = CardRenderer.Render(new CardData(
        emp.Name, emp.BloodGroup, emp.Position, emp.Uid,
        Validity.FormatValidity(validUntil), null));
    var token = Uid.FileToken(Uid.Normalize(emp.Uid) ?? emp.Uid);
    var png = Path.Combine(outDir, $"{token}_v{issue.Version}.png");
    var pdf = Path.ChangeExtension(png, ".pdf");
    Exporter.ExportPng(card, png);
    Exporter.ExportPdf(card, pdf);
    store.SetIssueOutputs(issue.Id, pdf, png);
    Console.WriteLine($"{emp.Name} v{issue.Version} -> {png}");
}
return 0;
