using System.Text;
using EvelWeb;

if (args is [Datei.Schalter]) { await Datei.ImKaefig(); return 0; }
Console.OutputEncoding = Encoding.UTF8;
if (args.Length != 1 || !Uri.TryCreate(args[0].Contains("://") ? args[0] : "https://" + args[0], UriKind.Absolute, out var adresse) || adresse.Scheme != "https" || adresse.UserInfo != "")
{
    Console.Error.WriteLine("evel-web https://beispiel.de");
    return 2;
}
if (await Adressen.Oeffentliche(adresse.IdnHost) is not { Length: > 0 })
{
    Console.Error.WriteLine("Diese Adresse liegt im eigenen Netz und ist gesperrt, oder es gibt sie nicht.");
    return 1;
}
try
{
    var (titel, text) = await Browser.Lies(adresse);
    Console.WriteLine($"Titel: {titel}\n\n{text}");
    return 0;
}
catch (SeitenFehler e) { Console.Error.WriteLine(e.Message); return 1; }
catch (Exception e) { Console.Error.WriteLine($"Der Browser ließ sich nicht starten ({e.GetType().Name}: {e.Message})"); return 1; }
