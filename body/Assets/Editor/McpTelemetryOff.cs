using System;
using UnityEditor;

namespace Nthplace.EditorTools
{
    // Keeps the third-party "MCP for Unity" package from sending usage telemetry.
    // The editor preference covers the Unity side; the environment variable is
    // inherited by the local server process that Unity starts.
    [InitializeOnLoad]
    static class McpTelemetryOff
    {
        static McpTelemetryOff()
        {
            Environment.SetEnvironmentVariable("UNITY_MCP_DISABLE_TELEMETRY", "true");
            Environment.SetEnvironmentVariable("DISABLE_TELEMETRY", "true");
            EditorPrefs.SetBool("MCPForUnity.TelemetryDisabled", true);
        }
    }
}
