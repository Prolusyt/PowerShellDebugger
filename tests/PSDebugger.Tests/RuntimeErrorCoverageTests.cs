using System.Text.RegularExpressions;
using PSDebugger.Core.Execution;
using PSDebugger.Core.Knowledge;
using PSDebugger.Core.Localization;

namespace PSDebugger.Tests;

/// <summary>
/// Runtime errors as PowerShell reports them (FullyQualifiedErrorId, exception type, category and
/// message recorded with PowerShell 7.4; German wording from Windows PowerShell 5.1) must be matched
/// to the right entry of data/Rules/runtime-errors.json.
/// </summary>
public class RuntimeErrorCoverageTests
{
    private static RuntimeErrorExplainer Explainer => RuntimeErrorExplainer.Default;

    private static string? MatchId(string fqid, string exceptionType, string category, string message) =>
        Explainer.Match(new RuntimeErrorInfo
        {
            FullyQualifiedErrorId = fqid,
            ExceptionType = exceptionType,
            Category = category,
            Message = message,
            Terminating = true,
            Line = 1,
        })?.Id;

    [Theory]
    // own errors
    [InlineData("ThrowFromScript", "Meine Meldung", "System.Management.Automation.RuntimeException", "OperationStopped", "Meine Meldung")]
    [InlineData("ThrowFromScript", "ScriptHalted", "System.Management.Automation.RuntimeException", "OperationStopped", "ScriptHalted")]
    [InlineData("ThrowFromScript", "eigene Datei fehlt", "System.IO.FileNotFoundException", "OperationStopped", "eigene Datei fehlt")]
    [InlineData("ThrowFromScript", "Access denied for user", "System.Management.Automation.RuntimeException", "OperationStopped", "Access denied for user")]
    [InlineData("WriteErrorFromScript", "Microsoft.PowerShell.Commands.WriteErrorException", "Microsoft.PowerShell.Commands.WriteErrorException", "NotSpecified", "Eigener Fehler")]
    [InlineData("WriteErrorFromScript", "Microsoft.PowerShell.Commands.WriteErrorException,f", "Microsoft.PowerShell.Commands.WriteErrorException", "NotSpecified", "im f")]
    [InlineData("WriteErrorFromScript", "MeineId", "Microsoft.PowerShell.Commands.WriteErrorException", "InvalidData", "x")]
    [InlineData("CallDepthOverflow", "CallDepthOverflow", "System.Management.Automation.RuntimeException", "InvalidOperation", "The script failed due to call depth overflow.")]
    // strings, numbers, conversion
    [InlineData("FormatOperatorError", "FormatError", "System.Management.Automation.RuntimeException", "InvalidOperation", "Error formatting a string: Index (zero based) must be greater than or equal to zero and less than the size of the argument list..")]
    [InlineData("FormatOperatorError", "FormatError", "System.Management.Automation.RuntimeException", "InvalidOperation", "Error formatting a string: Format specifier was invalid..")]
    [InlineData("ConvertBaseDigits", "FormatException", "System.Management.Automation.MethodInvocationException", "NotSpecified", "Exception calling \"ToInt32\" with \"2\" argument(s): \"Could not find any recognizable digits.\"")]
    [InlineData("ConvertBaseDigits", "FormatException", "System.Management.Automation.MethodInvocationException", "NotSpecified", "Exception calling \"ToInt32\" with \"2\" argument(s): \"Additional non-parsable characters are at the end of the string.\"")]
    [InlineData("ConvertBaseDigits", "ArgumentException", "System.Management.Automation.MethodInvocationException", "NotSpecified", "Exception calling \"ToInt32\" with \"2\" argument(s): \"Invalid Base.\"")]
    [InlineData("ConvertBaseDigits", "ArgumentException", "System.Management.Automation.MethodInvocationException", "NotSpecified", "Ausnahme beim Aufrufen von \"ToInt32\" mit 2 Argument(en): \"Ungültige Basis.\"")]
    [InlineData("NumberTooLarge", "InvalidCastIConvertible", "System.Management.Automation.RuntimeException", "InvalidArgument", "Cannot convert value \"300\" to type \"System.Byte\". Error: \"Value was either too large or too small for an unsigned byte.\"")]
    [InlineData("NumberTooLarge", "InvalidCastFromStringToInteger", "System.Management.Automation.RuntimeException", "InvalidArgument", "Cannot convert value \"99999999999\" to type \"System.Int32\". Error: \"Value was either too large or too small for an Int32.\"")]
    [InlineData("NumberTooLarge", "CannotConvertArgumentNoMessage,Microsoft.PowerShell.Commands.GetChildItemCommand", "System.Management.Automation.ParameterBindingException", "InvalidArgument", "Cannot bind parameter 'Depth'. Cannot convert value \"-1\" to type \"System.UInt32\". Error: \"Value was either too large or too small for a UInt32.\"")]
    [InlineData("DateTimeConversion", "InvalidCastParseTargetInvocationWithFormatProvider", "System.Management.Automation.RuntimeException", "InvalidArgument", "Cannot convert value \"31.02.2024\" to type \"System.DateTime\". Error: \"String '31.02.2024' was not recognized as a valid DateTime.\"")]
    [InlineData("DateTimeConversion", "FormatException", "System.Management.Automation.MethodInvocationException", "NotSpecified", "Exception calling \"Parse\" with \"1\" argument(s): \"The string 'abc' was not recognized as a valid DateTime. There is an unknown word starting at index '0'.\"")]
    [InlineData("DateTimeConversion", "FormatException", "System.Management.Automation.MethodInvocationException", "NotSpecified", "Exception calling \"ParseExact\" with \"3\" argument(s): \"The DateTime represented by the string '2024-13-01' is not supported in calendar 'System.Globalization.GregorianCalendar'.\"")]
    [InlineData("DateTimeConversion", "CannotConvertArgumentNoMessage,Microsoft.PowerShell.Commands.GetDateCommand", "System.Management.Automation.ParameterBindingException", "InvalidArgument", "Cannot bind parameter 'Date'. Cannot convert value \"abc\" to type \"System.DateTime\". Error: \"The string 'abc' was not recognized as a valid DateTime.\"")]
    [InlineData("DateTimeConversion", "InvalidCastParseTargetInvocationWithFormatProvider", "System.Management.Automation.RuntimeException", "InvalidArgument", "Der Wert \"31.02.2024\" kann nicht in den Typ \"System.DateTime\" konvertiert werden. Fehler: \"Die Zeichenfolge wurde nicht als gültiges DateTime erkannt.\"")]
    [InlineData("ComparisonFailure", "ComparisonFailure", "System.Management.Automation.RuntimeException", "InvalidOperation", "Could not compare \"12/14/2026 09:24:09\" to \"abc\". Error: \"Cannot convert value \"abc\" to type \"System.DateTime\".\"")]
    [InlineData("ComparisonFailure", "ComparisonFailure", "System.Management.Automation.RuntimeException", "InvalidOperation", "Could not compare \"5\" to \"12/14/2026 10:33:55\". Error: \"Cannot convert value \"12/14/2026 10:33:55\" to type \"System.Int32\". Error: \"Invalid cast from 'DateTime' to 'Int32'.\"\"")]
    [InlineData("ComparisonFailure", "NotIcomparable", "System.Management.Automation.RuntimeException", "InvalidOperation", "Cannot compare \"System.Collections.Hashtable\" because it is not IComparable.")]
    [InlineData("ComparisonFailure", "PSObjectCompareTo", "System.Management.Automation.ExtendedTypeSystemException", "NotSpecified", "Cannot compare \"@{a=1}\" to \"1\" because the objects are not the same type or the object \"@{a=1}\" does not implement \"IComparable\".")]
    // 5 -lt 'zehn' is a plain conversion error, not ComparisonFailure
    [InlineData("InvalidCast", "InvalidCastFromStringToInteger", "System.Management.Automation.RuntimeException", "InvalidArgument", "Cannot convert value \"zehn\" to type \"System.Int32\". Error: \"The input string 'zehn' was not in a correct format.\"")]
    [InlineData("InvalidXml", "InvalidCastToXmlDocument", "System.Management.Automation.RuntimeException", "InvalidArgument", "Cannot convert value \"<a>\" to type \"System.Xml.XmlDocument\". Error: \"Data at the root level is invalid. Line 1, position 1.\"")]
    [InlineData("TypeNotFound", "TypeNotFound", "System.Management.Automation.RuntimeException", "InvalidOperation", "Unable to find type [Gibts.Nicht].")]
    [InlineData("TypeNotFound", "TypeNotFound,Microsoft.PowerShell.Commands.NewObjectCommand", "System.Management.Automation.PSArgumentException", "InvalidType", "Cannot find type [Gibts.Nicht]: verify that the assembly containing this type is loaded.")]
    [InlineData("AddTypeCompileError", "SOURCE_CODE_ERROR,Microsoft.PowerShell.Commands.AddTypeCommand", "System.Exception", "InvalidData", "(1,22): error CS1519: Invalid token '}' in class, record, struct, or interface member declaration")]
    [InlineData("AddTypeCompileError", "COMPILER_ERRORS,Microsoft.PowerShell.Commands.AddTypeCommand", "System.InvalidOperationException", "InvalidData", "Cannot add type. Compilation errors occurred.")]
    // hashtables, collections, properties
    [InlineData("HashtableDuplicateKey", "ArgumentException", "System.Management.Automation.MethodInvocationException", "NotSpecified", "Exception calling \"Add\" with \"2\" argument(s): \"Item has already been added. Key in dictionary: 'a'  Key being added: 'a'\"")]
    [InlineData("HashtableDuplicateKey", "ArgumentException", "System.Management.Automation.MethodInvocationException", "NotSpecified", "Exception calling \"Add\" with \"2\" argument(s): \"An item with the same key has already been added. Key: a\"")]
    [InlineData("HashtableDuplicateKey", "ArgumentException", "System.Management.Automation.MethodInvocationException", "NotSpecified", "Ausnahme beim Aufrufen von \"Add\" mit 2 Argument(en): \"Das Element wurde bereits hinzugefügt. Schlüssel in Wörterbuch: \"a\"  Hinzuzufügender Schlüssel: \"a\"\"")]
    [InlineData("DuplicateKeyInHashLiteral", "DuplicateKeyInHashLiteral", "System.Management.Automation.ParseException", "ParserError", "At C:\\x\\dup.ps1:1 char:8\n+ @{a=1; a=2}\n+        ~\nDuplicate keys 'a' are not allowed in hash literals.")]
    [InlineData("DuplicateKeyInHashLiteral", "DuplicateKeyInHashLiteral,Microsoft.PowerShell.Commands.InvokeExpressionCommand", "System.Management.Automation.ParseException", "ParserError", "Duplicate keys 'a' are not allowed in hash literals.")]
    [InlineData("HashtableAddition", "AddHashTableToNonHashTable", "System.Management.Automation.RuntimeException", "InvalidOperation", "A hash table can only be added to another hash table.")]
    [InlineData("FixedSizeCollection", "NotSupportedException", "System.Management.Automation.MethodInvocationException", "NotSpecified", "Exception calling \"Add\" with \"1\" argument(s): \"Collection was of a fixed size.\"")]
    [InlineData("FixedSizeCollection", "NotSupportedException", "System.Management.Automation.MethodInvocationException", "NotSpecified", "Ausnahme beim Aufrufen von \"Add\" mit 1 Argument(en): \"Die Auflistung hatte eine feste Größe.\"")]
    [InlineData("CollectionModified", "System.InvalidOperationException", "System.InvalidOperationException", "OperationStopped", "Collection was modified; enumeration operation may not execute.")]
    [InlineData("ReadOnlyProperty", "PropertyAssignmentException", "System.Management.Automation.RuntimeException", "InvalidOperation", "'Length' is a ReadOnly property.")]
    [InlineData("PropertyAssignmentFailed", "PropertyAssignmentException", "System.Management.Automation.RuntimeException", "InvalidOperation", "The property 'Gibts' cannot be found on this object. Verify that the property exists and can be set.")]
    [InlineData("PropertyAssignmentFailed", "PropertyNotFound", "System.Management.Automation.RuntimeException", "InvalidOperation", "The property 'a' cannot be found on this object. Verify that the property exists and can be set.")]
    [InlineData("StrictModeFunctionCallWithParens", "StrictModeFunctionCallWithParens", "System.Management.Automation.RuntimeException", "InvalidOperation", "The function or command was called as if it were a method. Parameters should be separated by spaces.")]
    [InlineData("ReadKeyNotSupported", "InvalidOperationException", "System.Management.Automation.MethodInvocationException", "NotSpecified", "Exception calling \"ReadKey\" with \"1\" argument(s): \"Cannot read keys when either application does not have a console or when console input has been redirected. Try Console.Read.\"")]
    [InlineData("ReadKeyNotSupported", "NotSupportedException", "System.Management.Automation.MethodInvocationException", "NotSpecified", "Exception calling \"ReadKey\" with \"1\" argument(s): \"ReadKey wird vom Debugger-Host nicht unterstützt. Verwende Read-Host.\"")]
    [InlineData("NonInteractivePrompt", "InvalidOperation,Microsoft.PowerShell.Commands.ReadHostCommand", "System.Management.Automation.PSInvalidOperationException", "InvalidOperation", "PowerShell is in NonInteractive mode. Read and Prompt functionality is not available.")]
    [InlineData("NonInteractivePrompt", "InvalidOperation,Microsoft.PowerShell.Commands.RemoveItemCommand", "System.Management.Automation.PSInvalidOperationException", "InvalidOperation", "PowerShell is in NonInteractive mode. Read and Prompt functionality is not available.")]
    // parameters
    [InlineData("SwitchOrBoolParameterValue", "CannotConvertArgument,Microsoft.PowerShell.Commands.GetChildItemCommand", "System.Management.Automation.ParameterBindingException", "InvalidArgument", "Cannot convert 'System.String' to the type 'System.Management.Automation.SwitchParameter' required by parameter 'Recurse'. ")]
    [InlineData("SwitchOrBoolParameterValue", "ParameterArgumentTransformationError,f", "System.Management.Automation.ParameterBindingArgumentTransformationException", "InvalidData", "Cannot process argument transformation on parameter 'x'. Cannot convert value \"System.String\" to type \"System.Boolean\". Boolean parameters accept only Boolean values and numbers, such as $True, $False, 1 or 0.")]
    [InlineData("InvalidEncoding", "ParameterArgumentTransformationError,Microsoft.PowerShell.Commands.GetContentCommand", "System.Management.Automation.ParameterBindingArgumentTransformationException", "InvalidData", "Cannot process argument transformation on parameter 'Encoding'. 'Foo' is not a supported encoding name. For information on defining a custom encoding, see the documentation for the Encoding.RegisterProvider method.")]
    [InlineData("InvalidEncoding", "CannotConvertArgumentNoMessage,Microsoft.PowerShell.Commands.GetContentCommand", "System.Management.Automation.ParameterBindingException", "InvalidArgument", "Cannot bind parameter 'Encoding'. Cannot convert value \"Foo\" to type \"Microsoft.PowerShell.Commands.FileSystemCmdletProviderEncoding\". Error: \"Unable to match the identifier name Foo to a valid enumerator name.\"")]
    [InlineData("EnumValueNotValid", "SubstringDisambiguationEnumParseThrewAnException", "System.Management.Automation.RuntimeException", "InvalidArgument", "Cannot convert value \"Montag\" to type \"System.DayOfWeek\". Error: \"Unable to match the identifier name Montag to a valid enumerator name. Specify one of the following enumerator names and try again:\nSunday, Monday\"")]
    [InlineData("EnumValueNotValid", "CannotConvertArgumentNoMessage,Microsoft.PowerShell.Commands.GetChildItemCommand", "System.Management.Automation.ParameterBindingException", "InvalidArgument", "Cannot bind parameter 'Attributes'. Cannot convert value \"Foo\" to type \"System.Management.Automation.FlagsExpression`1[System.IO.FileAttributes]\". Error: \"Unable to match the identifier name Foo to a valid enumerator name.\"")]
    [InlineData("ArrayGivenForSingleValue", "CannotConvertArgument,Microsoft.PowerShell.Commands.GetChildItemCommand", "System.Management.Automation.ParameterBindingException", "InvalidArgument", "Cannot convert 'System.Object[]' to the type 'System.String' required by parameter 'Filter'. Specified method is not supported.")]
    [InlineData("ParameterNotInSet", "ParameterArgumentValidationError,f", "System.Management.Automation.ParameterBindingValidationException", "InvalidData", "Cannot validate argument on parameter 'x'. The argument \"c\" does not belong to the set \"a,b\" specified by the ValidateSet attribute. Supply an argument that is in the set and then try the command again.")]
    [InlineData("ParameterOutOfRange", "ParameterArgumentValidationError,f", "System.Management.Automation.ParameterBindingValidationException", "InvalidData", "Cannot validate argument on parameter 'x'. The 9 argument is greater than the maximum allowed range of 5. Supply an argument that is less than or equal to 5 and then try the command again.")]
    [InlineData("ParameterOutOfRange", "ParameterArgumentValidationError,Microsoft.PowerShell.Commands.StartSleepCommand", "System.Management.Automation.ParameterBindingValidationException", "InvalidData", "Cannot validate argument on parameter 'Seconds'. The -1 argument is less than the minimum allowed range of 0. Supply an argument that is greater than or equal to 0 and then try the command again.")]
    [InlineData("ParameterPatternMismatch", "ParameterArgumentValidationError,f", "System.Management.Automation.ParameterBindingValidationException", "InvalidData", "Cannot validate argument on parameter 'x'. The argument \"abc\" does not match the \"^\\d+$\" pattern. Supply an argument that matches \"^\\d+$\" and try the command again.")]
    [InlineData("ParameterPatternMismatch", "ParameterArgumentValidationError,f", "System.Management.Automation.ParameterBindingValidationException", "InvalidData", "Das Argument für den Parameter \"x\" kann nicht überprüft werden. Das Argument \"abc\" entspricht nicht dem Muster \"^\\d+$\". Geben Sie ein Argument an, das \"^\\d+$\" entspricht, und führen Sie den Befehl erneut aus.")]
    [InlineData("ParameterValidationScriptFailed", "ParameterArgumentValidationError,f", "System.Management.Automation.ParameterBindingValidationException", "InvalidData", "Cannot validate argument on parameter 'x'. The \"$_ -gt 1\" validation script for the argument with value \"0\" did not return a result of True. Determine why the validation script failed, and then try the command again.")]
    [InlineData("ParameterNullOrEmpty", "ParameterArgumentValidationError,f", "System.Management.Automation.ParameterBindingValidationException", "InvalidData", "Cannot validate argument on parameter 'x'. The argument is null or empty. Provide an argument that is not null or empty, and then try the command again.")]
    [InlineData("ParameterNullOrEmpty", "ParameterArgumentValidationErrorNullNotAllowed,Microsoft.PowerShell.Commands.JoinPathCommand", "System.Management.Automation.ParameterBindingValidationException", "InvalidData", "Cannot bind argument to parameter 'Path' because it is null.")]
    [InlineData("ParameterNullOrEmpty", "ParameterArgumentValidationErrorEmptyStringNotAllowed,f", "System.Management.Automation.ParameterBindingValidationException", "InvalidData", "Cannot bind argument to parameter 'x' because it is an empty string.")]
    [InlineData("ParameterNullOrEmpty", "NullPathNotPermitted,Microsoft.PowerShell.Commands.TestPathCommand", "System.ArgumentNullException", "InvalidArgument", "Value cannot be null. (Parameter 'The provided Path argument was null or an empty collection.')")]
    [InlineData("ParameterNullOrEmpty", "ParameterArgumentValidationError,f", "System.Management.Automation.ParameterBindingValidationException", "InvalidData", "Cannot validate argument on parameter 'x'. The argument is null. Provide a valid value for the argument, and then try running the command again.")]
    [InlineData("ParameterNullOrEmpty", "ParameterArgumentValidationError,f", "System.Management.Automation.ParameterBindingValidationException", "InvalidData", "Das Argument für den Parameter \"x\" kann nicht überprüft werden. Das Argument ist NULL. Geben Sie einen gültigen Wert für das Argument an, und führen Sie den Befehl erneut aus.")]
    // commands, modules
    [InlineData("CommandNotFoundScriptInCurrentDir", "CommandNotFoundException", "System.Management.Automation.CommandNotFoundException", "ObjectNotFound", "The term 'hier.ps1' is not recognized as a name of a cmdlet, function, script file, or executable program.")]
    [InlineData("CommandNotFoundScriptInCurrentDir", "CommandNotFoundException", "System.Management.Automation.CommandNotFoundException", "ObjectNotFound", "Die Benennung \"hier.ps1\" wurde nicht als Name eines Cmdlet, einer Funktion, einer Skriptdatei oder eines ausführbaren Programms erkannt.")]
    [InlineData("WindowsPowerShellOnlyCommand", "CommandNotFoundException", "System.Management.Automation.CommandNotFoundException", "ObjectNotFound", "The term 'Get-WmiObject' is not recognized as a name of a cmdlet, function, script file, or executable program.")]
    [InlineData("WindowsPowerShellOnlyCommand", "CommandNotFoundException", "System.Management.Automation.CommandNotFoundException", "ObjectNotFound", "The term 'Get-EventLog' is not recognized as a name of a cmdlet, function, script file, or executable program.")]
    [InlineData("ModuleNotFound", "Modules_ModuleNotFound,Microsoft.PowerShell.Commands.ImportModuleCommand", "System.IO.FileNotFoundException", "ResourceUnavailable", "The specified module 'NichtVorhandenXyz' was not loaded because no valid module file was found in any module directory.")]
    [InlineData("HelpNotFound", "HelpNotFound,Microsoft.PowerShell.Commands.GetHelpCommand", "Microsoft.PowerShell.Commands.HelpNotFoundException", "ResourceUnavailable", "Get-Help could not find Gibts-Nicht in a help file in this session.")]
    [InlineData("GetMemberNoObject", "NoObjectInGetMember,Microsoft.PowerShell.Commands.GetMemberCommand", "System.InvalidOperationException", "CloseError", "You must specify an object for the Get-Member cmdlet.")]
    [InlineData("GetMemberNoObject", "", "", "", "Sie müssen ein Objekt für das Cmdlet \"Get-Member\" angeben.")]
    [InlineData("VariableNotFound", "VariableNotFound,Microsoft.PowerShell.Commands.GetVariableCommand", "System.Management.Automation.ItemNotFoundException", "ObjectNotFound", "Cannot find a variable with the name 'gibtsnicht'.")]
    // files and paths
    [InlineData("ContentOnDirectory", "GetContainerContentException,Microsoft.PowerShell.Commands.GetContentCommand", "System.InvalidOperationException", "InvalidOperation", "Unable to get content because it is a directory: '/'. Please use 'Get-ChildItem' instead.")]
    [InlineData("ContentOnDirectory", "System.NotSupportedException,Microsoft.PowerShell.Commands.SetContentCommand", "System.NotSupportedException", "NotSpecified", "Unable to clear content of '/' because it is a directory. Clear-Content is only supported on files.")]
    [InlineData("TargetFolderMissing", "FileOpenFailure,Microsoft.PowerShell.Commands.OutFileCommand", "System.IO.DirectoryNotFoundException", "OpenError", "Could not find a part of the path '/tmp/pw/fehlt/ordner/a.txt'.")]
    [InlineData("TargetFolderMissing", "GetContentWriterDirectoryNotFoundError,Microsoft.PowerShell.Commands.SetContentCommand", "System.IO.DirectoryNotFoundException", "ObjectNotFound", "Could not find a part of the path '/tmp/pw/fehlt/ordner/a.txt'.")]
    [InlineData("TargetFolderMissing", "FileOpenFailure,Microsoft.PowerShell.Commands.ExportCsvCommand", "System.IO.DirectoryNotFoundException", "OpenError", "Could not find a part of the path '/tmp/pw/fehlt/ordner/a.csv'.")]
    [InlineData("TargetFolderMissing", "CopyFileInfoItemIOError,Microsoft.PowerShell.Commands.CopyItemCommand", "System.IO.DirectoryNotFoundException", "WriteError", "Could not find a part of the path '/tmp/pw/gibtsnicht/unter/c.txt'.")]
    [InlineData("MoveRenameTargetExists", "RenameItemIOError,Microsoft.PowerShell.Commands.RenameItemCommand", "System.IO.IOException", "WriteError", "The file '/tmp/pw/r2.txt' already exists.")]
    [InlineData("MoveRenameTargetExists", "MoveFileInfoItemIOError,Microsoft.PowerShell.Commands.MoveItemCommand", "System.IO.IOException", "WriteError", "Cannot create a file when that file already exists.")]
    [InlineData("MoveRenameTargetExists", "MoveFileInfoItemIOError,Microsoft.PowerShell.Commands.MoveItemCommand", "System.IO.IOException", "WriteError", "The file '/tmp/pw/b.txt' already exists.")]
    [InlineData("RenameItemNewNameIsPath", "Argument,Microsoft.PowerShell.Commands.RenameItemCommand", "System.Management.Automation.PSArgumentException", "InvalidArgument", "Cannot rename the specified target, because it represents a path or device name.")]
    [InlineData("CopyOntoItself", "CopyError,Microsoft.PowerShell.Commands.CopyItemCommand", "System.IO.IOException", "WriteError", "Cannot overwrite the item /tmp/pw/c.txt with itself.")]
    [InlineData("InvalidPathSyntax", "FileOpenFailure,Microsoft.PowerShell.Commands.OutFileCommand", "System.NotSupportedException", "OpenError", "The given path's format is not supported.")]
    [InlineData("InvalidPathSyntax", "System.IO.IOException,Microsoft.PowerShell.Commands.OutFileCommand", "System.IO.IOException", "OpenError", "The filename, directory name, or volume label syntax is incorrect. : 'C:\\Temp\\log_12:30.txt'")]
    [InlineData("InvalidPathSyntax", "FileOpenFailure,Microsoft.PowerShell.Commands.OutFileCommand", "System.ArgumentException", "OpenError", "Unzulässige Zeichen im Pfad.")]
    [InlineData("PathTooLong", "ItemExistsPathTooLongError,Microsoft.PowerShell.Commands.GetItemCommand", "System.IO.PathTooLongException", "InvalidArgument", "The path '/tmp/aaaa' is too long.")]
    [InlineData("InvalidWildcardPattern", "RuntimeException", "System.Management.Automation.WildcardPatternException", "NotSpecified", "The specified wildcard character pattern is not valid: [abc")]
    [InlineData("InvalidWildcardPattern", "GetDynamicParametersException,Microsoft.PowerShell.Commands.GetItemCommand", "System.Management.Automation.ParameterBindingException", "InvalidArgument", "Cannot retrieve the dynamic parameters for the cmdlet. The specified wildcard character pattern is not valid: Foto [1.jpg")]
    // closed brackets are a valid wildcard: no error, the file is just "not found" with -Path
    [InlineData("PathNotFound", "ItemNotFound,Microsoft.PowerShell.Commands.GetContentCommand", "System.Exception", "ObjectNotFound", "An object at the specified path ./Foto [1].jpg does not exist, or has been filtered by the -Include or -Exclude parameter.")]
    [InlineData("CsvDuplicateHeader", "AlreadyPresentPSMemberInfoInternalCollectionAdd,Microsoft.PowerShell.Commands.ImportCsvCommand", "System.Management.Automation.ExtendedTypeSystemException", "NotSpecified", "The member \"a\" is already present.")]
    [InlineData("CsvDuplicateHeader", "Argument,Microsoft.PowerShell.Commands.ImportCsvCommand", "System.Management.Automation.ExtendedTypeSystemException", "InvalidArgument", "The member \"a\" is already present.")]
    [InlineData("ConvertFromJsonFailed", "System.ArgumentException,Microsoft.PowerShell.Commands.ConvertFromJsonCommand", "System.ArgumentException", "NotSpecified", "Conversion from JSON failed with error: Unexpected end when deserializing object. Path 'a', line 1, position 8.")]
    [InlineData("ConvertFromJsonFailed", "System.ArgumentException,Microsoft.PowerShell.Commands.ConvertFromJsonCommand", "System.ArgumentException", "NotSpecified", "Ungültiger JSON-Grundtyp: hallo.")]
    // web, network, remoting
    [InlineData("WebConnectionFailed", "WebCmdletWebResponseException,Microsoft.PowerShell.Commands.InvokeWebRequestCommand", "System.Net.Http.HttpRequestException", "InvalidOperation", "Name or service not known")]
    [InlineData("WebConnectionFailed", "WebCmdletWebResponseException,Microsoft.PowerShell.Commands.InvokeRestMethodCommand", "System.Net.Http.HttpRequestException", "InvalidOperation", "No such host is known. (nonexistent-host.invalid:80)")]
    [InlineData("WebConnectionFailed", "WebCmdletWebResponseException,Microsoft.PowerShell.Commands.InvokeWebRequestCommand", "System.Net.WebException", "InvalidOperation", "Der Remotename konnte nicht aufgelöst werden: \"nonexistent-host.invalid\"")]
    [InlineData("WebConnectionFailed", "System.Threading.Tasks.TaskCanceledException,Microsoft.PowerShell.Commands.InvokeWebRequestCommand", "System.Threading.Tasks.TaskCanceledException", "NotSpecified", "The request was canceled due to the configured HttpClient.Timeout of 5 seconds elapsing.")]
    [InlineData("WebConnectionFailed", "WebCmdletWebResponseException,Microsoft.PowerShell.Commands.InvokeWebRequestCommand", "System.Net.Http.HttpRequestException", "InvalidOperation", "The SSL connection could not be established, see inner exception.")]
    [InlineData("WebConnectionFailed", "WebCmdletWebResponseException,Microsoft.PowerShell.Commands.InvokeWebRequestCommand", "System.Net.Http.HttpRequestException", "InvalidOperation", "Cannot determine the frame size or a corrupted frame was received.")]
    [InlineData("WebConnectionFailed", "WebCmdletWebResponseException,Microsoft.PowerShell.Commands.InvokeRestMethodCommand", "System.Net.Http.HttpRequestException", "InvalidOperation", "The remote certificate is invalid because of errors in the certificate chain: UntrustedRoot")]
    [InlineData("WebConnectionFailed", "WebCmdletWebResponseException,Microsoft.PowerShell.Commands.InvokeWebRequestCommand", "System.Net.Http.HttpRequestException", "InvalidOperation", "No route to host (10.255.255.1:80)")]
    [InlineData("WebConnectionFailed", "WebCmdletWebResponseException,Microsoft.PowerShell.Commands.InvokeWebRequestCommand", "System.Net.WebException", "InvalidOperation", "The request was aborted: Could not create SSL/TLS secure channel.")]
    [InlineData("WebConnectionFailed", "WebCmdletWebResponseException,Microsoft.PowerShell.Commands.InvokeRestMethodCommand", "System.Net.WebException", "InvalidOperation", "The underlying connection was closed: Could not establish trust relationship for the SSL/TLS secure channel.")]
    [InlineData("WebConnectionFailed", "WebCmdletWebResponseException,Microsoft.PowerShell.Commands.InvokeWebRequestCommand", "System.Net.WebException", "InvalidOperation", "The underlying connection was closed: An unexpected error occurred on a send.")]
    [InlineData("WebConnectionFailed", "WebCmdletWebResponseException,Microsoft.PowerShell.Commands.InvokeWebRequestCommand", "System.Net.WebException", "InvalidOperation", "Die Anfrage wurde abgebrochen: Es konnte kein geschützter SSL/TLS-Kanal erstellt werden.")]
    [InlineData("WebConnectionFailed", "WebCmdletWebResponseException,Microsoft.PowerShell.Commands.InvokeWebRequestCommand", "System.Net.WebException", "InvalidOperation", "Die zugrunde liegende Verbindung wurde geschlossen: Unerwarteter Fehler beim Senden.")]
    [InlineData("WebConnectionFailed", "WebException", "System.Management.Automation.MethodInvocationException", "NotSpecified", "Exception calling \"DownloadString\" with \"1\" argument(s): \"The SSL connection could not be established, see inner exception.\"")]
    [InlineData("WebHttpError", "WebCmdletWebResponseException,Microsoft.PowerShell.Commands.InvokeWebRequestCommand", "Microsoft.PowerShell.Commands.HttpResponseException", "InvalidOperation", "Response status code does not indicate success: 404 (Not Found).")]
    [InlineData("WebHttpError", "WebCmdletWebResponseException,Microsoft.PowerShell.Commands.InvokeRestMethodCommand", "Microsoft.PowerShell.Commands.HttpResponseException", "InvalidOperation", "{\"error\":\"not found\"}")]
    [InlineData("WebHttpError", "WebCmdletWebResponseException,Microsoft.PowerShell.Commands.InvokeWebRequestCommand", "System.Net.WebException", "InvalidOperation", "Der Remoteserver hat einen Fehler zurückgegeben: (404) Nicht gefunden.")]
    [InlineData("WebHttpError", "WebCmdletWebResponseException,Microsoft.PowerShell.Commands.InvokeWebRequestCommand", "Microsoft.PowerShell.Commands.HttpResponseException", "InvalidOperation", "Response status code does not indicate success: 500 (Internal Server Error).")]
    [InlineData("WebHttpError", "WebCmdletWebResponseException,Microsoft.PowerShell.Commands.InvokeWebRequestCommand", "Microsoft.PowerShell.Commands.HttpResponseException", "InvalidOperation", "404 Not Found404 Not Foundnginx")]
    [InlineData("WebHttpError", "WebCmdletWebResponseException,Microsoft.PowerShell.Commands.InvokeRestMethodCommand", "Microsoft.PowerShell.Commands.HttpResponseException", "InvalidOperation", "\n{\n  \"message\": \"Not Found\",\n  \"documentation_url\": \"https://docs.example.com/rest\"\n}")]
    [InlineData("WebHttpError", "WebCmdletWebResponseException,Microsoft.PowerShell.Commands.InvokeWebRequestCommand", "Microsoft.PowerShell.Commands.HttpResponseException", "InvalidOperation", "Bitte zuerst anmelden")]
    [InlineData("WebHttpError", "WebCmdletWebResponseException,Microsoft.PowerShell.Commands.InvokeRestMethodCommand", "System.Net.WebException", "InvalidOperation", "{\"message\":\"Bad credentials\",\"documentation_url\":\"https://docs.example.com/rest\"}")]
    [InlineData("WebHttpError", "WebCmdletWebResponseException,Microsoft.PowerShell.Commands.InvokeWebRequestCommand", "System.Net.WebException", "InvalidOperation", "Server Error 404 - File or directory not found. The resource you are looking for might have been removed.")]
    [InlineData("WebHttpError", "WebCmdletWebResponseException,Microsoft.PowerShell.Commands.InvokeWebRequestCommand", "System.Net.WebException", "InvalidOperation", "Die angeforderte Seite gibt es nicht.")]
    [InlineData("WebHttpError", "WebException", "System.Management.Automation.MethodInvocationException", "NotSpecified", "Exception calling \"DownloadString\" with \"1\" argument(s): \"The remote server returned an error: (404) Not Found.\"")]
    [InlineData("WebInvalidUri", "System.UriFormatException,Microsoft.PowerShell.Commands.InvokeWebRequestCommand", "System.UriFormatException", "NotSpecified", "Invalid URI: The hostname could not be parsed.")]
    [InlineData("WebInvalidUri", "WebCmdletIEDomNotSupportedException,Microsoft.PowerShell.Commands.InvokeWebRequestCommand", "System.NotSupportedException", "NotImplemented", "The 'htp' scheme is not supported.")]
    [InlineData("TestConnectionFailed", "TestConnectionException,Microsoft.PowerShell.Commands.TestConnectionCommand", "System.Net.NetworkInformation.PingException", "ResourceUnavailable", "Testing connection to computer 'nonexistent-host-xyz.invalid' failed: Cannot resolve the target name.")]
    [InlineData("RemotingConnectionFailed", "CreateRemoteRunspaceFailed", "System.Management.Automation.Remoting.PSRemotingTransportException", "InvalidArgument", "This parameter set requires WSMan, and no supported WSMan client library was found.")]
    [InlineData("RemotingConnectionFailed", "CannotConnect,PSSessionStateBroken", "System.Management.Automation.Remoting.PSRemotingTransportException", "OpenError", "Connecting to remote server server01 failed with the following error message : WinRM cannot complete the operation.")]
    // CIM / events (Windows-only; ids and texts from Windows PowerShell / PowerShell 7 on Windows)
    [InlineData("CimInvalidClass", "HRESULT 0x80041010,Microsoft.Management.Infrastructure.CimCmdlets.GetCimInstanceCommand", "Microsoft.Management.Infrastructure.CimException", "MetadataError", "Invalid class ")]
    [InlineData("CimInvalidClass", "GetWMIManagementException,Microsoft.PowerShell.Commands.GetWmiObjectCommand", "System.Management.ManagementException", "InvalidType", "Ungültige Klasse \"Win32_Nonsense\"")]
    [InlineData("CimInvalidQuery", "HRESULT 0x80041017,Microsoft.Management.Infrastructure.CimCmdlets.GetCimInstanceCommand", "Microsoft.Management.Infrastructure.CimException", "InvalidArgument", "Invalid query ")]
    [InlineData("NoMatchingEvents", "NoMatchingEventsFound,Microsoft.PowerShell.Commands.GetWinEventCommand", "System.Exception", "ObjectNotFound", "No events were found that match the specified selection criteria.")]
    [InlineData("NoMatchingEvents", "GetEventLogNoEntriesFound,Microsoft.PowerShell.Commands.GetEventLogCommand", "System.ArgumentException", "ObjectNotFound", "No matches found")]
    [InlineData("EventLogNotFound", "NoMatchingLogsFound,Microsoft.PowerShell.Commands.GetWinEventCommand", "System.Exception", "ObjectNotFound", "There is not an event log on the localhost computer that matches \"Anwendung\".")]
    [InlineData("EventLogNotFound", "System.InvalidOperationException,Microsoft.PowerShell.Commands.GetEventLogCommand", "System.InvalidOperationException", "NotSpecified", "The event log 'Anwendung' on computer '.' does not exist.")]
    // existing entries that must keep (or newly get) their match
    [InlineData("OpAdditionNotSupported", "MethodNotFound", "System.Management.Automation.RuntimeException", "InvalidOperation", "Method invocation failed because [System.Collections.Hashtable] does not contain a method named 'op_Multiply'.")]
    [InlineData("MethodNotFound", "MethodNotFound", "System.Management.Automation.RuntimeException", "InvalidOperation", "Method invocation failed because [System.Math] does not contain a method named 'Gibts'.")]
    [InlineData("InvalidCast", "InvalidCastFromStringToInteger", "System.Management.Automation.RuntimeException", "InvalidArgument", "Cannot convert value \"abc\" to type \"System.Int32\". Error: \"The input string 'abc' was not in a correct format.\"")]
    [InlineData("MethodInvocationFailed", "RuntimeException", "System.Management.Automation.MethodInvocationException", "NotSpecified", "Exception calling \"Invoke\" with \"1\" argument(s): \"innen\"")]
    [InlineData("CommandNotFound", "CommandNotFoundException", "System.Management.Automation.CommandNotFoundException", "ObjectNotFound", "The term 'Get-Foo-Bar' is not recognized as a name of a cmdlet, function, script file, or executable program.")]
    [InlineData("CommandNotFound", "CommandNotFoundException", "System.Management.Automation.CommandNotFoundException", "ObjectNotFound", "The term './gibtsnicht.ps1' is not recognized as a name of a cmdlet, function, script file, or executable program.")]
    [InlineData("PathNotFound", "PathNotFound,Microsoft.PowerShell.Commands.SetLocationCommand", "System.Management.Automation.ItemNotFoundException", "ObjectNotFound", "Cannot find path '/nichtda' because it does not exist.")]
    [InlineData("ItemExists", "NewItemIOError,Microsoft.PowerShell.Commands.NewItemCommand", "System.IO.IOException", "WriteError", "The file '/tmp/pw/n1.txt' already exists.")]
    [InlineData("ItemExists", "DirectoryExist,Microsoft.PowerShell.Commands.NewItemCommand", "System.IO.IOException", "ResourceExists", "An item with the specified name /tmp/pw/nd already exists.")]
    [InlineData("ParameterValidation", "ParameterArgumentValidationError,f", "System.Management.Automation.ParameterBindingValidationException", "InvalidData", "Cannot validate argument on parameter 'x'. The character length of the 3 argument is too long.")]
    [InlineData("ParameterBindingFailed", "ParameterArgumentTransformationError,f", "System.Management.Automation.ParameterBindingArgumentTransformationException", "InvalidData", "Cannot process argument transformation on parameter 'x'. Cannot convert value \"abc\" to type \"System.Int32\". Error: \"The input string 'abc' was not in a correct format.\"")]
    [InlineData("PropertyNotFoundStrict", "PropertyNotFoundStrict", "System.Management.Automation.PropertyNotFoundException", "NotSpecified", "The property 'b' cannot be found on this object. Verify that the property exists.")]
    [InlineData("InvalidRegex", "InvalidRegex,Microsoft.PowerShell.Commands.SelectStringCommand", "System.ArgumentException", "InvalidArgument", "The string [abc is not a valid regular expression: Invalid pattern '[abc' at offset 4. Unterminated [] set.")]
    [InlineData("IndexOutOfRange", "System.IndexOutOfRangeException", "System.IndexOutOfRangeException", "OperationStopped", "Index was outside the bounds of the array.")]
    [InlineData("InvokeMethodOnNull", "InvokeMethodOnNull", "System.Management.Automation.RuntimeException", "InvalidOperation", "You cannot call a method on a null-valued expression.")]
    [InlineData("ExecutionPolicy", "UnauthorizedAccess", "System.Management.Automation.PSSecurityException", "SecurityError", "File C:\\x.ps1 cannot be loaded because running scripts is disabled on this system.")]
    [InlineData("AccessDenied", "FileOpenFailure,Microsoft.PowerShell.Commands.OutFileCommand", "System.UnauthorizedAccessException", "OpenError", "Access to the path '/' is denied.")]
    // a folder instead of a file: Windows PowerShell 5.1 (Get-/Set-Content) and PowerShell 7 (Export-Csv) say "access denied"
    [InlineData("AccessDenied", "GetContentReaderUnauthorizedAccessError,Microsoft.PowerShell.Commands.GetContentCommand", "System.UnauthorizedAccessException", "PermissionDenied", "Access to the path 'C:\\Temp\\Daten' is denied.")]
    [InlineData("AccessDenied", "GetContentWriterUnauthorizedAccessError,Microsoft.PowerShell.Commands.SetContentCommand", "System.UnauthorizedAccessException", "PermissionDenied", "Der Zugriff auf den Pfad \"C:\\Temp\\Daten\" wurde verweigert.")]
    [InlineData("AccessDenied", "FileOpenFailure,Microsoft.PowerShell.Commands.ExportCsvCommand", "System.UnauthorizedAccessException", "OpenError", "Access to the path '/tmp/pw/ordner' is denied.")]
    [InlineData("StartProcessFailed", "InvalidOperationException,Microsoft.PowerShell.Commands.StartProcessCommand", "System.InvalidOperationException", "InvalidOperation", "This command cannot be run due to the error: The system cannot find the file specified.")]
    public void Real_runtime_errors_get_the_right_explanation(string expectedId, string fqid, string exceptionType, string category, string message)
    {
        Assert.Equal(expectedId, MatchId(fqid, exceptionType, category, message));
    }

    [Fact]
    public void Script_throw_is_only_detected_for_own_throw_statements()
    {
        // same text as id but reported by Write-Error -ErrorId (category NotSpecified): not a throw
        Assert.NotEqual("ThrowFromScript", MatchId("x", "Microsoft.PowerShell.Commands.WriteErrorException", "NotSpecified", "x"));
        // .NET exception surfacing as OperationStopped: id is the type name, not the message
        Assert.NotEqual("ThrowFromScript", MatchId("System.IndexOutOfRangeException", "System.IndexOutOfRangeException", "OperationStopped", "Index was outside the bounds of the array."));
        Assert.NotEqual("ThrowFromScript", MatchId("", "", "", ""));
        // the throw wins even when the thrown text looks like a known PowerShell error
        Assert.Equal("ThrowFromScript", MatchId("Cannot find path 'x' because it does not exist.", "System.Management.Automation.RuntimeException", "OperationStopped", "Cannot find path 'x' because it does not exist."));
    }

    [Fact]
    public void Throw_explanation_is_shown_with_the_thrown_text()
    {
        var err = new RuntimeErrorInfo { FullyQualifiedErrorId = "Datei fehlt", Message = "Datei fehlt", Category = "OperationStopped", ExceptionType = "System.Management.Automation.RuntimeException", Terminating = true, Line = 3 };
        var x = Explainer.Explain(err);
        Assert.Equal("ThrowFromScript", x.Entry?.Id);
        Assert.Contains("throw", x.Entry!.Title.De);
        Assert.Contains("throw", x.Entry.Title.En);
        Assert.Contains("Datei fehlt", x.ToText());
        Assert.False(string.IsNullOrWhiteSpace(x.HowToFix));
    }

    [Fact]
    public void Message_gated_error_ids_need_the_message_too()
    {
        // FormatException alone is too generic for the "number base" explanation
        Assert.NotEqual("ConvertBaseDigits", MatchId("FormatException", "System.Management.Automation.MethodInvocationException", "NotSpecified", "Exception calling \"Foo\" with \"0\" argument(s): \"Bar.\""));
        Assert.Equal("MethodInvocationFailed", MatchId("FormatException", "System.Management.Automation.MethodInvocationException", "NotSpecified", "Exception calling \"Foo\" with \"0\" argument(s): \"Bar.\""));
        // a plain ArgumentException from a method call does not become a duplicate-key explanation
        Assert.NotEqual("HashtableDuplicateKey", MatchId("ArgumentException", "System.Management.Automation.MethodInvocationException", "NotSpecified", "Exception calling \"GetEncoding\" with \"1\" argument(s): \"'foo' is not valid.\""));
    }

    [Fact]
    public void Every_entry_has_texts_in_both_languages_and_valid_patterns()
    {
        var entries = Explainer.Entries;
        Assert.True(entries.Count >= 100, $"expected at least 100 entries, got {entries.Count}");
        Assert.Equal(entries.Count, entries.Select(e => e.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        var kb = KnowledgeBase.Default;
        foreach (var e in entries)
        {
            Assert.False(string.IsNullOrWhiteSpace(e.Id));
            foreach (var (name, text) in new[] { ("title", e.Title), ("why", e.Why), ("howToFix", e.HowToFix) })
            {
                Assert.False(string.IsNullOrWhiteSpace(text.De), $"{e.Id}: {name}.de is empty");
                Assert.False(string.IsNullOrWhiteSpace(text.En), $"{e.Id}: {name}.en is empty");
            }
            Assert.True(e.ErrorIds.Count + e.ErrorIdsWithMessage.Count + e.ExceptionTypes.Count + e.MessagePatterns.Count > 0 || e.MatchesThrow,
                $"{e.Id}: no way to match this entry");
            if (e.ErrorIdsWithMessage.Count > 0)
                Assert.True(e.MessagePatterns.Count > 0, $"{e.Id}: errorIdsWithMessage needs messagePatterns");
            foreach (var p in e.ErrorIds.Concat(e.ErrorIdsWithMessage).Concat(e.MessagePatterns))
            {
                var ex = Record.Exception(() => new Regex(p, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant));
                Assert.True(ex == null, $"{e.Id}: invalid regex '{p}': {ex?.Message}");
            }
            if (e.KbTopic != null)
                Assert.True(kb.GetTopic(e.KbTopic) != null, $"{e.Id}: unknown kbTopic '{e.KbTopic}'");
        }
    }

    [Fact]
    public void Corrected_explanations_stay_accurate()
    {
        RuntimeErrorEntry Entry(string id) => Explainer.Entries.Single(e => e.Id == id);
        foreach (var lang in new[] { "de", "en" })
        {
            string Text(LocText t) => lang == "de" ? t.De : t.En;

            // Copy-Item overwrites silently; Move-Item only with -Force; Rename-Item never
            var move = Entry("MoveRenameTargetExists");
            Assert.Contains("Copy-Item", Text(move.Why));
            Assert.Contains("Test-Path", Text(move.HowToFix));
            Assert.DoesNotContain("Copy-Item)", Text(move.HowToFix));

            // "access denied" is often a folder instead of a file: checked before the administrator hint
            var denied = Text(Entry("AccessDenied").HowToFix);
            Assert.Contains("-PathType Container", denied);
            Assert.True(denied.IndexOf("-PathType Container", StringComparison.Ordinal) < denied.IndexOf("dministrator", StringComparison.Ordinal), lang + ": folder check must come first");

            // TLS 1.2 hint for Windows PowerShell 5.1
            Assert.Contains("[Net.SecurityProtocolType]::Tls12", Text(Entry("WebConnectionFailed").HowToFix));

            // only an unclosed [ is an invalid wildcard; closed brackets are "not found" with -Path
            Assert.Contains(" [1.jpg'", Text(Entry("InvalidWildcardPattern").Why));
            Assert.Contains("-LiteralPath", Text(Entry("PathNotFound").HowToFix));
        }
        // New-Item creates intermediate folders without -Force
        Assert.DoesNotContain("-Force legt auch Zwischenordner an", Entry("TargetFolderMissing").HowToFix.De);
        Assert.DoesNotContain("-Force also creates intermediate folders", Entry("TargetFolderMissing").HowToFix.En);
    }

    [Fact]
    public void Http_status_explanation_needs_an_http_answer()
    {
        // WebCmdletWebResponseException alone (any connection problem) is not an HTTP status error
        Assert.Empty(Explainer.Entries.Single(e => e.Id == "WebHttpError").ErrorIds);
        Assert.NotEqual("WebHttpError", MatchId("WebCmdletWebResponseException,Microsoft.PowerShell.Commands.InvokeWebRequestCommand", "System.Net.Http.HttpRequestException", "InvalidOperation", "Received an unexpected EOF or 0 bytes from the transport stream."));
    }

    [Fact]
    public void Dangerous_fixes_are_never_offered_automatically()
    {
        foreach (var id in new[] { "ExecutionPolicy", "AccessDenied", "NonInteractivePrompt", "MoveRenameTargetExists", "RemotingConnectionFailed", "ModuleNotFound" })
            Assert.True(Explainer.Entries.Single(e => e.Id == id).NeverAutoFix, id);
    }
}
