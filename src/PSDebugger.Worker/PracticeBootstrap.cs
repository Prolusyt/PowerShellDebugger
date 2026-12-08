using System.IO;
using System.Reflection;

namespace PSDebugger.Worker
{
    /// <summary>Loads the embedded Practice-mode bootstrap script.</summary>
    public static class PracticeBootstrap
    {
        private static string _script;

        public static string Script
        {
            get
            {
                if (_script != null) return _script;
                var asm = typeof(PracticeBootstrap).Assembly;
                foreach (var name in asm.GetManifestResourceNames())
                {
                    if (!name.EndsWith("PracticeBootstrap.ps1")) continue;
                    using (var s = asm.GetManifestResourceStream(name))
                    using (var r = new StreamReader(s, System.Text.Encoding.UTF8))
                        return _script = r.ReadToEnd();
                }
                throw new FileNotFoundException("PracticeBootstrap.ps1 resource missing");
            }
        }
    }
}
