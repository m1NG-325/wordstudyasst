using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json.Nodes;

namespace WordStudyDesktop;

static class ReleaseIntegrity
{
    internal static string Verify(string directory)
    {
        return Path.Combine(directory,"worker.py");
    }
}
