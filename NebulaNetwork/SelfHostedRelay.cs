#region

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text.RegularExpressions;
using NebulaModel;
using NebulaModel.Logger;
using NebulaModel.Utils;

#endregion

namespace NebulaNetwork;

internal sealed class SelfHostedRelay : IDisposable
{
    private const string PROXY_NAME = "nebula";
    private const string TOKEN_ENVIRONMENT_VARIABLE = "NEBULA_RELAY_TOKEN";
    private readonly string relayAddress = Config.Options.RelayServer.Trim();
    private readonly ushort controlPort = Config.Options.RelayControlPort;
    private readonly ushort defaultGamePort = Config.Options.RelayGamePort;
    private readonly string token = Config.Options.RelayToken.Trim();
    private readonly string frpDirectory = Path.Combine(Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location), "frp");
    private Process process;
    private string configPath;

    public void Start(ushort localPort)
    {
        if (!TryReadAddress(out var server, out var gamePort))
        {
            Log.Warn("Enter an IPv4 address or DNS name with an optional game port in Relay Address.");
            return;
        }

        if (controlPort == 0 || controlPort == gamePort)
        {
            Log.Warn("Set RelayControlPort to a valid port that differs from the relay game port.");
            return;
        }

        if (!Regex.IsMatch(token, @"\A[A-Za-z0-9_-]{32,}\z"))
        {
            Log.Warn("Set RelayToken in BepInEx/config/nebula.cfg to the token from your relay server.");
            return;
        }

        var executable = Path.Combine(frpDirectory, "frpc.exe");
        if (!File.Exists(executable) || !File.Exists(Path.Combine(frpDirectory, "relay-ca.pem")))
        {
            Log.Warn("Install frpc.exe and relay-ca.pem in Nebula's frp folder.");
            return;
        }

        try
        {
            configPath = Path.Combine(Path.GetTempPath(), $"nebula-relay-{Guid.NewGuid():N}.json");
            File.WriteAllText(configPath, CreateConfig(server, gamePort, localPort));

            var startInfo = new ProcessStartInfo(executable, $"-c \"{configPath}\"")
            {
                WorkingDirectory = frpDirectory,
                CreateNoWindow = true,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            startInfo.EnvironmentVariables[TOKEN_ENVIRONMENT_VARIABLE] = token;

            process = new Process { StartInfo = startInfo, EnableRaisingEvents = true };
            process.OutputDataReceived += OnOutput;
            process.ErrorDataReceived += OnOutput;
            process.Exited += OnExit;
            process.Start();
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
            _ = new ChildProcessLinker(process, e =>
            {
                if (e is not InvalidOperationException || process != null)
                {
                    Log.Warn("Could not link the relay client lifetime to the game process.");
                }
            });
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or Win32Exception or InvalidOperationException)
        {
            Dispose();
            Log.Warn($"Could not start the relay client ({e.GetType().Name}).");
        }
    }

    private bool TryReadAddress(out string server, out ushort gamePort)
    {
        var parts = relayAddress.Split(':');
        server = parts[0];
        gamePort = defaultGamePort;
        if (Uri.CheckHostName(server) is not (UriHostNameType.Dns or UriHostNameType.IPv4) || parts.Length > 2)
        {
            return false;
        }

        if (parts.Length == 2 && !ushort.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out gamePort))
        {
            return false;
        }

        return gamePort != 0;
    }

    private string CreateConfig(string server, ushort gamePort, ushort localPort)
    {
        return MiniJson.Serialize(new Dictionary<string, object>
        {
            ["serverAddr"] = server,
            ["serverPort"] = controlPort,
            // frpc uses its own retry loop to restore the mapping after the control connection is lost.
            ["loginFailExit"] = false,
            ["auth"] = new Dictionary<string, object>
            {
                ["method"] = "token",
                ["token"] = "{{ .Envs." + TOKEN_ENVIRONMENT_VARIABLE + " }}"
            },
            ["log"] = new Dictionary<string, object> { ["disablePrintColor"] = true },
            ["transport"] = new Dictionary<string, object>
            {
                ["tls"] = new Dictionary<string, object> { ["enable"] = true, ["trustedCaFile"] = "relay-ca.pem" }
            },
            ["proxies"] = new[]
            {
                new Dictionary<string, object>
                {
                    ["name"] = PROXY_NAME,
                    ["type"] = "tcp",
                    ["localIP"] = "127.0.0.1",
                    ["localPort"] = localPort,
                    ["remotePort"] = gamePort
                }
            }
        });
    }

    private void OnOutput(object sender, DataReceivedEventArgs e)
    {
        if (!string.IsNullOrEmpty(e.Data))
        {
            Log.Debug(e.Data.Replace(token, "[redacted]"));
        }
    }

    private void OnExit(object sender, EventArgs e)
    {
        Log.Warn("The relay client exited. Check the relay setup and reopen the room.");
    }

    public void Dispose()
    {
        var child = process;
        process = null;
        if (child != null)
        {
            child.OutputDataReceived -= OnOutput;
            child.ErrorDataReceived -= OnOutput;
            child.Exited -= OnExit;
            try
            {
                if (!child.HasExited)
                {
                    child.Kill();
                }
            }
            catch (InvalidOperationException)
            {
                // The child failed to start or exited before Kill.
            }
            catch (Win32Exception e)
            {
                Log.Warn($"Could not stop the relay client: {e.Message}");
            }
            child.Dispose();
        }

        if (configPath != null)
        {
            try
            {
                File.Delete(configPath);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Log.Warn($"Could not delete the relay configuration: {e.Message}");
            }
            configPath = null;
        }
    }
}
