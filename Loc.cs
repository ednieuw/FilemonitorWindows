using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows.Markup;
using MonitorFolder.Engine;

namespace MonitorFolder;

/// <summary>
/// English and Dutch. The English text of a string is its own key: <c>Loc.T("Clear")</c> gives "Clear"
/// on an English Windows and "Wis" on a Dutch one, and a string that is not in the table is shown in
/// English, so a forgotten translation is never a blank. The language follows the Windows display
/// language. (The Mac and iOS apps use the same Dutch words.)
/// </summary>
public static class Loc
{
    private static readonly bool Dutch =
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("nl", StringComparison.OrdinalIgnoreCase);

    public static string T(string english) =>
        Dutch && Nl.TryGetValue(english, out var dutch) ? dutch : english;

    /// <summary>A translated format string with its values filled in.</summary>
    public static string F(string english, params object[] args)
    {
        try { return string.Format(CultureInfo.CurrentCulture, T(english), args); }
        catch (FormatException) { return english; }
    }

    /// <summary>The name of a kind of event, in the language of the screen (log files always use English).</summary>
    public static string Kind(ChangeKind kind) => T(kind.EnglishName());

    private static readonly Dictionary<string, string> Nl = new()
    {
        // Kinds
        ["Changed"] = "Gewijzigd",
        ["Added"] = "Toegevoegd",
        ["Deleted"] = "Verwijderd",
        ["Renamed"] = "Hernoemd",
        ["Info"] = "Info",

        // Main window
        ["Monitored path :"] = "Bewaakt pad :",
        ["Monitored path : (none, choose a folder)"] = "Bewaakt pad : (geen, kies een map)",
        ["MonitorFolder  Version: {0}  EdSoft 2026"] = "MonitorFolder  Versie: {0}  EdSoft 2026",
        [@"Type or paste a folder, a disk or a network share (\\server\share) and press Enter, or drop a folder on the window."] =
            @"Typ of plak een map, een schijf of een netwerkschijf (\\server\share) en druk op Enter, of sleep een map naar het venster.",
        ["Choose Folder…"] = "Kies map…",
        ["Choose Folder"] = "Kies map",
        ["Options"] = "Opties",
        ["Details"] = "Details",
        ["Show or hide the panel with totals and charts"] = "Toon of verberg het paneel met totalen en grafieken",
        ["Check network folders every {0} s"] = "Controleer netwerkmappen elke {0} s",
        ["Full scan of big shares every {0} min"] = "Volledige scan van grote schijven elke {0} min",
        ["Quick checks of big shares: off"] = "Snelle controles van grote schijven: uit",
        ["Quick checks off"] = "Snelle controles uit",
        ["network folder, checked every {0} s"] = "netwerkmap, controle elke {0} s",
        ["network folder, quick checks every {0} s, full scan every {1} min"] = "grote netwerkmap: snelle controles elke {0} s, volledige scan elke {1} min",
        ["scanning… {0} items so far, {1}"] = "scannen… {0} items tot nu toe, {1}",
        ["Scan complete: {0} items in {1}. Changes are reported from now on."] = "Scan klaar: {0} items in {1}. Wijzigingen worden vanaf nu gemeld.",
        ["Live events for network folders"] = "Live gebeurtenissen voor netwerkmappen",
        ["Appearance"] = "Weergave",
        ["Follow Windows"] = "Windows volgen",
        ["Light"] = "Licht",
        ["Dark"] = "Donker",
        ["Lines in the log"] = "Regels in het log",
        ["Filter"] = "Filter",
        ["Show only some kinds of events, or paths that contain some text (Ctrl+Shift+F)"] =
            "Toon alleen bepaalde soorten gebeurtenissen, of paden die tekst bevatten (Ctrl+Shift+F)",
        ["Save"] = "Bewaar",
        ["Save the lines on show to a file, as CSV or text (Ctrl+S)"] =
            "Bewaar de getoonde regels in een bestand, als CSV of tekst (Ctrl+S)",
        ["Clear"] = "Wis",
        ["Clear the log and the list of deleted files (Ctrl+K)"] = "Wis het log en de lijst met verwijderde bestanden (Ctrl+K)",
        ["Search paths"] = "Zoek in paden",
        ["Reset"] = "Herstel",
        ["Latest"] = "Laatste",
        ["Deleted files"] = "Verwijderde bestanden",
        ["Too many lines. Last {0} shown."] = "Te veel regels. Laatste {0} getoond.",
        ["The log could not be saved"] = "Het log kon niet worden bewaard",
        ["Text"] = "Tekst",

        // Status line
        ["live events"] = "live gebeurtenissen",
        ["starting…"] = "starten…",
        ["folder not available"] = "map niet beschikbaar",
        ["Watching for"] = "Bewaakt al",
        ["1 exclusion"] = "1 uitsluiting",
        ["{0} exclusions"] = "{0} uitsluitingen",
        ["log file problem"] = "probleem met logbestand",
        ["logging to file"] = "logt naar bestand",
        ["{0} seconds"] = "{0} seconden",
        ["{0} minutes"] = "{0} minuten",
        ["{0} h {1} min"] = "{0} u {1} min",
        ["{0} d {1} h"] = "{0} d {1} u",

        // Options menu
        ["Recent addresses"] = "Recente mappen",
        ["Show Folder in Explorer"] = "Toon map in Verkenner",
        ["Exclude List…"] = "Uitsluitlijst…",
        ["Alerts…"] = "Meldingen…",
        ["Log to File…"] = "Log naar bestand…",
        ["{0} lines"] = "{0} regels",
        ["Combine bursts into one line"] = "Voeg pieken samen tot één regel",
        ["Keep monitoring in the notification area when the window is closed"] =
            "Blijf bewaken in het systeemvak als het venster gesloten is",
        ["Quit MonitorFolder"] = "Stop MonitorFolder",
        ["Show Window"] = "Toon venster",
        ["MonitorFolder: {0} new events"] = "MonitorFolder: {0} nieuwe gebeurtenissen",

        // Log lines and right-click menu
        ["was"] = "was",
        ["{0} times"] = "{0} keer",
        ["{0} items in {1}"] = "{0} items in {1}",
        ["▸ show"] = "▸ toon",
        ["… and {0} more are not listed here; they are in the totals and, if it is on, the log file"] =
            "… en nog {0} staan hier niet; ze zitten in de totalen en, als dat aan staat, in het logbestand",
        ["Copy Path"] = "Kopieer pad",
        ["Show in Explorer"] = "Toon in Verkenner",
        ["Exclude Folder “{0}”"] = "Sluit map “{0}” uit",
        ["Exclude Folders Named “{0}”"] = "Sluit mappen met de naam “{0}” uit",
        ["Exclude Files Named “{0}”"] = "Sluit bestanden met de naam “{0}” uit",
        ["Exclude “*.{0}” Files"] = "Sluit “*.{0}”-bestanden uit",
        ["Excluded"] = "Uitgesloten",
        ["These rules cover the whole watched folder, so nothing is reported."] =
            "Deze regels dekken de hele bewaakte map, dus er wordt niets gemeld.",

        // Monitor notices
        ["Cannot read this folder. For a network share: is it still connected?"] =
            "Kan deze map niet lezen. Bij een netwerkschijf: is die nog verbonden?",
        ["Folder is available again"] = "Map is weer beschikbaar",
        ["Folder is not available"] = "Map is niet beschikbaar",
        ["The system dropped some events; recent changes may be missing"] =
            "Het systeem heeft enkele gebeurtenissen laten vallen; recente wijzigingen kunnen ontbreken",

        // Alerts
        ["{0} events, the last: {1}"] = "{0} gebeurtenissen, de laatste: {1}",

        // Details panel
        ["Status"] = "Status",
        ["No folder chosen yet."] = "Nog geen map gekozen.",
        ["Mode"] = "Modus",
        ["Live events"] = "Live gebeurtenissen",
        ["State"] = "Toestand",
        ["Watching"] = "Bewaakt",
        ["Starting…"] = "Starten…",
        ["Folder not available"] = "Map niet beschikbaar",
        ["Excluding"] = "Uitsluitingen",
        ["Nothing is excluded."] = "Er is niets uitgesloten.",
        ["1 rule"] = "1 regel",
        ["{0} rules"] = "{0} regels",
        ["Log to File"] = "Log naar bestand",
        ["Totals since start"] = "Totalen sinds start",
        ["Events"] = "Gebeurtenissen",
        ["Activity"] = "Activiteit",
        ["This minute"] = "Deze minuut",
        ["Busiest minute"] = "Drukste minuut",
        ["{0} at {1}"] = "{0} om {1}",
        ["No activity in the last {0} minutes"] = "Geen activiteit in de laatste {0} minuten",
        ["Last hour, per minute"] = "Laatste uur, per minuut",
        ["Busiest folders"] = "Drukste mappen",
        ["Types"] = "Soorten",
        ["(outside)"] = "(buiten)",
        ["(root)"] = "(hoofdmap)",
        ["(folder)"] = "(map)",
        ["(hidden)"] = "(verborgen)",
        ["(no extension)"] = "(geen extensie)",
        ["(other)"] = "(overig)",

        // Settings window
        ["Exclude List"] = "Uitsluitlijst",
        [@"One rule per line. A name or pattern (Cache, *.tmp, ~$*) matches any file or folder with that name below the watched folder. A path with a slash (Projects\Old, .\photos) is relative to the watched folder; D:\Temp or \\server\share\Trash is an absolute path. Case does not matter."] =
            @"Eén regel per regel. Een naam of patroon (Cache, *.tmp, ~$*) past op elk bestand of elke map met die naam onder de bewaakte map. Een pad met een schuine streep (Projects\Old, .\photos) is relatief aan de bewaakte map; D:\Temp of \\server\share\Trash is een absoluut pad. Hoofdletters maken niet uit.",
        ["Choose a folder first."] = "Kies eerst een map.",
        ["This list belongs to “{0}”."] = "Deze lijst hoort bij “{0}”.",
        ["Suggestions"] = "Suggesties",
        ["Add Folder…"] = "Voeg map toe…",
        ["Use for New Folders"] = "Gebruik voor nieuwe mappen",
        ["The exclude list of every folder you watch for the first time starts as this one. Alerts are not copied."] =
            "De uitsluitlijst van elke map die je voor het eerst bewaakt begint als deze. Meldingen worden niet gekopieerd.",
        ["Windows system noise"] = "Ruis van het Windows-systeem",
        ["The recycle bin, the system's own folders and files that every disk is full of"] =
            "De prullenbak, de eigen mappen en bestanden van het systeem: waar elke schijf vol mee staat",
        ["Office and Windows leftovers"] = "Office- en Windows-restanten",
        ["Lock files and temporary files that appear and vanish while people work on a share"] =
            "Vergrendel- en tijdelijke bestanden die verschijnen en verdwijnen terwijl mensen op een netwerkschijf werken",
        ["Mac and NAS leftovers"] = "Restanten van Mac en NAS",
        ["What Macs and network drives leave on a share"] = "Wat Macs en netwerkschijven op een schijf achterlaten",
        ["Home Assistant"] = "Home Assistant",
        ["The database, logs and Python packages that change all the time or hold tens of thousands of files"] =
            "De database, logs en Python-pakketten die voortdurend veranderen of tienduizenden bestanden bevatten",
        ["Developer folders"] = "Ontwikkelaarsmappen",
        ["Version control and build output"] = "Versiebeheer en build-uitvoer",
        ["Alerts"] = "Meldingen",
        ["You get a notification when an event of a chosen kind happens, on a path that contains the text (if any). A rule notifies at most once every 30 seconds; what happens in between arrives as one notification with a count."] =
            "Je krijgt een melding wanneer een gebeurtenis van een gekozen soort plaatsvindt, op een pad dat de tekst bevat (als die er is). Een regel meldt hooguit eens per 30 seconden; wat er tussendoor gebeurt komt samen als één melding met een aantal.",
        ["Add Alert"] = "Voeg melding toe",
        ["No alerts for “{0}”."] = "Geen meldingen voor “{0}”.",
        ["Remove alert"] = "Verwijder melding",
        ["Only paths containing (optional)"] = "Alleen paden met (optioneel)",
        ["Write every event to a file"] = "Schrijf elke gebeurtenis naar een bestand",
        ["One file per day in this folder, named MonitorFolder log <watched folder> <date>. Every event is written, also those the log on screen has dropped or combined. Log files inside the watched folder are left out of the watching."] =
            "Eén bestand per dag in deze map, met de naam MonitorFolder log <bewaakte map> <datum>. Elke gebeurtenis wordt geschreven, ook die het log op het scherm heeft laten vallen of samengevoegd. Logbestanden in de bewaakte map worden buiten de bewaking gelaten.",
        ["Format"] = "Indeling",
        ["Not logging to a file."] = "Er wordt niet naar een bestand gelogd.",
        ["Cannot write: {0}"] = "Kan niet schrijven: {0}",
        ["Writing to “{0}”: {1} events so far."] = "Schrijft naar “{0}”: tot nu toe {1} gebeurtenissen.",
        ["Done"] = "Gereed",
        ["Cancel"] = "Annuleer",
    };
}

/// <summary>
/// <c>{loc:T 'Clear'}</c> in XAML: the text in the language of the screen. The text goes between single
/// quotes; a backslash inside would be an escape character, so strings with backslashes are set in code.
/// </summary>
[MarkupExtensionReturnType(typeof(string))]
public sealed class TExtension : MarkupExtension
{
    public TExtension() { Key = ""; }
    public TExtension(string key) { Key = key; }

    [ConstructorArgument("key")]
    public string Key { get; set; }

    public override object ProvideValue(IServiceProvider serviceProvider) => Loc.T(Key);
}
