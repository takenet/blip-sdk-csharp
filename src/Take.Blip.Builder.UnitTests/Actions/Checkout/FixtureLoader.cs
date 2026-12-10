using System.IO;
using System.Runtime.CompilerServices;
using Newtonsoft.Json.Linq;

namespace Take.Blip.Builder.UnitTests.Actions.Checkout
{
    /// <summary>
    /// Loads fixtures from the Fixtures folder next to the test sources, using the caller file path, because the
    /// JSON files are not copied to the build output (the csproj is not changed).
    /// </summary>
    internal static class FixtureLoader
    {
        public static string ReadText(string fileName, [CallerFilePath] string callerPath = null)
        {
            var directory = Path.Combine(Path.GetDirectoryName(callerPath), "Fixtures");
            return File.ReadAllText(Path.Combine(directory, fileName));
        }

        public static JObject ReadObject(string fileName, [CallerFilePath] string callerPath = null)
        {
            return JObject.Parse(ReadText(fileName, callerPath));
        }
    }
}
