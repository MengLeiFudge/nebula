#region

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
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
    private const string READY = "Relay ready";
    private const string CONNECTING = "Connecting to the relay";
    private const string EXITED = "The relay client exited. Check the relay setup and reopen the room";
    private const string PROXY_NAME = "nebula";
    private const string TOKEN_ENVIRONMENT_VARIABLE = "NEBULA_RELAY_TOKEN";
    private readonly string server = Config.Options.RelayServer.Trim();
    private readonly ushort controlPort = Config.Options.RelayControlPort;
    private readonly ushort gamePort = Config.Options.RelayGamePort;
    private readonly string token = Config.Options.RelayToken.Trim();
    private readonly string frpDirectory = Path.Combine(Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location), "frp");
    private volatile string status = CONNECTING;
    private volatile bool exited;
    private Process process;
    private string configPath;

    public (string Address, string Status) Info
    {
        get
        {
            var currentStatus = exited ? EXITED : status;
            return (currentStatus == READY ? $"{server}:{gamePort}" : null, currentStatus);
        }
    }

    public void Start(ushort localPort)
    {
        if (Uri.CheckHostName(server) is not (UriHostNameType.Dns or UriHostNameType.IPv4) ||
            controlPort == 0 || gamePort == 0 || controlPort == gamePort)
        {
            status = "Check the relay host and use different control and game ports";
            return;
        }

        if (!Regex.IsMatch(token, @"\A[A-Za-z0-9_-]{32,}\z"))
        {
            status = "Enter a relay token of at least 32 letters, digits, dashes, or underscores";
            return;
        }

        var executable = Path.Combine(frpDirectory, "frpc.exe");
        if (!File.Exists(executable) || !File.Exists(Path.Combine(frpDirectory, "relay-ca.pem")))
        {
            status = "Install frpc.exe and relay-ca.pem in Nebula's frp folder";
            return;
        }

        try
        {
            configPath = Path.Combine(Path.GetTempPath(), $"nebula-relay-{Guid.NewGuid():N}.json");
            File.WriteAllText(configPath, CreateConfig(localPort));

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
            status = "Could not start the relay client. Check the Nebula log";
            Log.Warn($"Could not start the relay client ({e.GetType().Name}).");
        }
    }

    private string CreateConfig(ushort localPort)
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
        var line = e.Data;
        if (line == null)
        {
            return;
        }

        if (line.Contains($"[{PROXY_NAME}] start proxy success"))
        {
            status = READY;
        }
        else if (line.Contains($"[{PROXY_NAME}] start error"))
        {
            status = "The relay rejected the game port. Check the server port allocation";
        }
        else if (line.Contains("try to connect to server") || line.Contains("heartbeat timeout"))
        {
            status = CONNECTING;
        }
        else if (line.Contains("login to the server failed") || line.Contains("connect to server error"))
        {
            status = "Relay connection failed. Check the address, server certificate, and token";
            Log.Debug(line.Replace(token, "[redacted]"));
        }
    }

    private void OnExit(object sender, EventArgs e)
    {
        exited = true;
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
