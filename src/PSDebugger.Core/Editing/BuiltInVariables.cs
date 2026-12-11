using PSDebugger.Core.Localization;

namespace PSDebugger.Core.Editing;

/// <summary>A built-in variable for the suggestion list ($PID, $HOME, $env:USERNAME …).</summary>
public sealed record BuiltInVariable(string Name, string De, string En, bool Ps7Only = false)
{
    public string Description => Loc.Pick(De, En) + (Ps7Only ? Loc.Pick("  (nur PowerShell 7)", "  (PowerShell 7 only)") : "");
}

/// <summary>Automatic, preference and environment variables offered after "$" next to the script's own variables.</summary>
public static class BuiltInVariables
{
    public static readonly IReadOnlyList<BuiltInVariable> All = new BuiltInVariable[]
    {
        new("_", "Das aktuelle Objekt in der Pipeline (in ForEach-Object, Where-Object, { … }).", "The current object in the pipeline (in ForEach-Object, Where-Object, { … })."),
        new("PSItem", "Wie $_: das aktuelle Objekt in der Pipeline.", "Same as $_: the current object in the pipeline."),
        new("PID", "Prozess-ID der PowerShell, in der das Skript läuft.", "Process ID of the PowerShell running the script."),
        new("HOME", "Benutzerordner, z. B. C:\\Users\\Name.", "The user's home folder, e.g. C:\\Users\\Name."),
        new("PWD", "Aktueller Ordner (Get-Location) als Pfadobjekt.", "Current folder (Get-Location) as a path object."),
        new("PSScriptRoot", "Ordner, in dem das laufende Skript liegt.", "Folder of the running script."),
        new("PSCommandPath", "Vollständiger Pfad des laufenden Skripts.", "Full path of the running script."),
        new("PSVersionTable", "Versionsinfos: $PSVersionTable.PSVersion, .PSEdition …", "Version information: $PSVersionTable.PSVersion, .PSEdition …"),
        new("PSEdition", "\"Desktop\" (Windows PowerShell 5.1) oder \"Core\" (PowerShell 7).", "\"Desktop\" (Windows PowerShell 5.1) or \"Core\" (PowerShell 7)."),
        new("PSHOME", "Installationsordner von PowerShell.", "PowerShell's installation folder."),
        new("PROFILE", "Pfad der Profildatei des Benutzers.", "Path of the user's profile script."),
        new("Host", "Das Konsolen-/Hostprogramm ($Host.UI, $Host.Version …).", "The console/host program ($Host.UI, $Host.Version …)."),
        new("args", "Argumente, die keinem Parameter zugeordnet wurden.", "Arguments not bound to a parameter."),
        new("input", "Pipeline-Eingabe einer Funktion ohne process-Block.", "Pipeline input of a function without a process block."),
        new("PSBoundParameters", "Die beim Aufruf angegebenen Parameter (Hashtable).", "The parameters given in the call (hashtable)."),
        new("MyInvocation", "Infos über den aktuellen Aufruf (Name, Zeile, Pfad).", "Information about the current call (name, line, path)."),
        new("Error", "Liste der letzten Fehler; $Error[0] ist der neueste.", "List of recent errors; $Error[0] is the newest."),
        new("LASTEXITCODE", "Exitcode des zuletzt gestarteten Programms (.exe).", "Exit code of the last external program (.exe)."),
        new("Matches", "Treffer des letzten -match (Hashtable mit Gruppen).", "Matches of the last -match (hashtable with groups)."),
        new("true", "Der Wahrheitswert wahr.", "The Boolean value true."),
        new("false", "Der Wahrheitswert falsch.", "The Boolean value false."),
        new("null", "Kein Wert. Vergleich immer als $null -eq $x schreiben.", "No value. Always compare as $null -eq $x."),
        new("ErrorActionPreference", "Was bei Fehlern passiert: Continue, Stop, SilentlyContinue …", "What happens on errors: Continue, Stop, SilentlyContinue …"),
        new("VerbosePreference", "Ob Write-Verbose angezeigt wird.", "Whether Write-Verbose is shown."),
        new("WarningPreference", "Was Write-Warning tut.", "What Write-Warning does."),
        new("DebugPreference", "Ob Write-Debug angezeigt wird.", "Whether Write-Debug is shown."),
        new("InformationPreference", "Ob Write-Information angezeigt wird.", "Whether Write-Information is shown."),
        new("ProgressPreference", "Ob Fortschrittsbalken angezeigt werden.", "Whether progress bars are shown."),
        new("ConfirmPreference", "Ab welcher Auswirkung PowerShell nachfragt.", "From which impact PowerShell asks for confirmation."),
        new("WhatIfPreference", "Wenn $true: alle Befehle mit -WhatIf.", "If $true: every command runs with -WhatIf."),
        new("OFS", "Trennzeichen, wenn ein Array in einen Text eingesetzt wird.", "Separator used when an array is put into a string."),
        new("PSCulture", "Sprache/Region der Sitzung, z. B. de-DE.", "Culture of the session, e.g. de-DE."),
        new("PSUICulture", "Sprache der Oberfläche, z. B. de-DE.", "UI language, e.g. de-DE."),
        new("ExecutionContext", "Zugriff auf die PowerShell-Engine (fortgeschritten).", "Access to the PowerShell engine (advanced)."),
        new("ShellId", "Kennung der Shell.", "Identifier of the shell."),
        new("StackTrace", "Aufrufstapel des letzten Fehlers.", "Stack trace of the last error."),
        new("NestedPromptLevel", "Verschachtelungstiefe der Eingabeaufforderung.", "Nesting level of the prompt."),
        new("IsWindows", "$true unter Windows.", "$true on Windows.", Ps7Only: true),
        new("IsLinux", "$true unter Linux.", "$true on Linux.", Ps7Only: true),
        new("IsMacOS", "$true unter macOS.", "$true on macOS.", Ps7Only: true),
        new("IsCoreCLR", "$true in PowerShell 7 (.NET Core).", "$true in PowerShell 7 (.NET Core).", Ps7Only: true),
        new("env:USERNAME", "Anmeldename des Benutzers.", "The user's login name."),
        new("env:COMPUTERNAME", "Name des Computers.", "Name of the computer."),
        new("env:USERPROFILE", "Benutzerordner, z. B. C:\\Users\\Name.", "The user's folder, e.g. C:\\Users\\Name."),
        new("env:USERDOMAIN", "Domäne oder Computername des Benutzers.", "The user's domain or computer name."),
        new("env:TEMP", "Ordner für temporäre Dateien.", "Folder for temporary files."),
        new("env:TMP", "Ordner für temporäre Dateien.", "Folder for temporary files."),
        new("env:APPDATA", "Roaming-Anwendungsdaten des Benutzers.", "The user's roaming application data."),
        new("env:LOCALAPPDATA", "Lokale Anwendungsdaten des Benutzers.", "The user's local application data."),
        new("env:ProgramFiles", "Ordner \"Programme\".", "The \"Program Files\" folder."),
        new("env:ProgramData", "Anwendungsdaten für alle Benutzer.", "Application data for all users."),
        new("env:windir", "Windows-Ordner, z. B. C:\\Windows.", "Windows folder, e.g. C:\\Windows."),
        new("env:SystemRoot", "Windows-Ordner, z. B. C:\\Windows.", "Windows folder, e.g. C:\\Windows."),
        new("env:SystemDrive", "Systemlaufwerk, z. B. C:.", "System drive, e.g. C:."),
        new("env:Path", "Ordner, in denen Programme gesucht werden (mit ; getrennt).", "Folders searched for programs (separated by ;)."),
        new("env:PSModulePath", "Ordner, in denen Module gesucht werden.", "Folders searched for modules."),
        new("env:OS", "Betriebssystem, z. B. Windows_NT.", "Operating system, e.g. Windows_NT."),
        new("env:PROCESSOR_ARCHITECTURE", "Prozessorarchitektur, z. B. AMD64.", "Processor architecture, e.g. AMD64."),
        new("env:NUMBER_OF_PROCESSORS", "Anzahl der Prozessorkerne.", "Number of processor cores."),
        new("env:HOMEDRIVE", "Laufwerk des Benutzerordners.", "Drive of the user's home folder."),
        new("env:HOMEPATH", "Pfad des Benutzerordners ohne Laufwerk.", "Path of the user's home folder without the drive."),
        new("env:PUBLIC", "Öffentlicher Benutzerordner.", "The public user folder."),
    };
}
