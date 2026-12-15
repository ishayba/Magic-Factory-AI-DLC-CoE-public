// פורטל "מפעל הקסם" AI-DLC CoE · AidlcSync
//
// מפתחות Data Protection של ASP.NET Core (הצפנת עוגיות ההתחברות) נשמרים באחסון המשותף.
// נדרש ב-Lambda: כל מופע מתחיל ריק, ובלי מפתחות משותפים משתמש היה מתנתק במעבר בין מופעים.
// ב-IIS לא בשימוש: המפתחות נשמרים בפרופיל של ה-Application Pool.
using System.Text.Json.Nodes;
using System.Xml.Linq;
using AidlcSync.Storage;
using Microsoft.AspNetCore.DataProtection.Repositories;

namespace AidlcSync.Hosting;

public sealed class StoreXmlRepository : IXmlRepository
{
    private const string Prefix = "dataprotection/";
    private readonly IIntentStore _store;
    public StoreXmlRepository(IIntentStore store) => _store = store;

    public IReadOnlyCollection<XElement> GetAllElements() =>
        _store.ListSettingsAsync(Prefix).GetAwaiter().GetResult()
            .Select(kv => kv.Value["xml"]?.GetValue<string>())
            .Where(x => !string.IsNullOrEmpty(x))
            .Select(x => XElement.Parse(x!))
            .ToList();

    public void StoreElement(XElement element, string friendlyName) =>
        _store.SaveSettingsAsync(Prefix + friendlyName, new JsonObject { ["xml"] = element.ToString(SaveOptions.DisableFormatting) }).GetAwaiter().GetResult();
}
