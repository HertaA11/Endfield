using System.Diagnostics;
using System.IO.Pipes;
using System.Net;
using System.Text;
using StardustUtils;

[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("TransportVerification")]

namespace Campofinale.Commands;

/// <summary>One local UI for the current robot conversation. It never accepts network messages.</summary>
internal static class FriendChatInput
{
    private static readonly object Sync = new();
    private static readonly UTF8Encoding Utf8 = new(false,true);
    private static readonly string AppPath = Path.Combine(AppContext.BaseDirectory, "FriendChatBar.exe");
    private sealed record Chat(Player Owner, CancellationTokenSource Stop);
    private static Chat? active;

    // Only the portable Windows package installs the optional UI next to this assembly.
    internal static Action? TestLauncher;
    internal static bool Available(Player player) =>
        OperatingSystem.IsWindows() && player.accountId == "1" && PlayerCommandInput.Enabled(player)
        && Server.config?.gameServer is { } game
        && IPAddress.TryParse(game.bindAddress, out var ip) && IPAddress.IsLoopback(ip)
        && (TestLauncher != null || (game.bindPort == 30080 && File.Exists(AppPath)));

    private static bool Connected(Player player) => Available(player) &&
        Server.clients.TryGetValue(player.connectionId, out var current) && ReferenceEquals(current,player);

    internal static void Open(Player player)
    {
        if (!Connected(player)) return;
        lock (Sync)
        {
            if (active != null) return;
            var chat = active = new Chat(player, new CancellationTokenSource());
            _ = Task.Run(() => Serve(chat));
        }
    }

    internal static void Close(Player player)
    {
        lock (Sync)
            if (ReferenceEquals(active?.Owner, player)) active!.Stop.Cancel();
    }

    internal static void Stop()
    {
        lock (Sync) active?.Stop.Cancel();
    }

    private static async Task Serve(Chat chat)
    {
        var player = chat.Owner;
        var token = chat.Stop.Token;
        try
        {
            if (!Connected(player) || token.IsCancellationRequested) return;
            string pipeName = $"Campofinale.Friend.{Server.config.gameServer.bindPort}.1";
            using var pipe = new NamedPipeServerStream(pipeName, PipeDirection.InOut, 1,
                PipeTransmissionMode.Byte, PipeOptions.CurrentUserOnly |
                PipeOptions.Asynchronous | PipeOptions.FirstPipeInstance);
            if (TestLauncher is { } startTest) startTest();
            else
            {
                using var ui = Process.Start(new ProcessStartInfo(AppPath)
                {
                    UseShellExecute = false, CreateNoWindow = true,
                    WorkingDirectory = AppContext.BaseDirectory
                });
                if (ui == null) return;
            }

            using (var connect = CancellationTokenSource.CreateLinkedTokenSource(token))
            {
                connect.CancelAfter(TimeSpan.FromSeconds(12));
                await pipe.WaitForConnectionAsync(connect.Token).ConfigureAwait(false);
            }
            if (TestLauncher == null) Logger.Print("[FriendChatBar] Connected to the local friend chat.");
            var bytes = new byte[2049];
            int used = 0;
            while (!token.IsCancellationRequested)
            {
                int read = await pipe.ReadAsync(bytes.AsMemory(used), token).ConfigureAwait(false);
                if (read == 0) break;
                used += read;
                int start = 0;
                for (int i=0; i<used; ++i)
                {
                    if (bytes[i] != 10) continue;
                    string input = Utf8.GetString(bytes, start, i-start).TrimEnd('\r');
                    start = i+1;
                    string reply;
                    lock (player.PlayerInputLock)
                    {
                        if (token.IsCancellationRequested || !Connected(player)) return;
                        reply = PlayerCommandInput.Run(player, input);
                    }
                    if (reply.Length > 64000)
                        reply = reply[..(char.IsHighSurrogate(reply[63999]) ? 63999 : 64000)] + "\n内容过长，已截断。";
                    var output = Encoding.ASCII.GetBytes(Convert.ToBase64String(Utf8.GetBytes(reply)) + "\n");
                    await pipe.WriteAsync(output, token).ConfigureAwait(false);
                }
                if (start > 0)
                {
                    Buffer.BlockCopy(bytes,start,bytes,0,used-start);
                    used -= start;
                }
                if (used == bytes.Length) break;
            }
        }
        catch (OperationCanceledException) { }
        catch (IOException) when (token.IsCancellationRequested) { }
        catch (Exception ex)
        {
            Logger.PrintWarn($"[FriendChatBar] {ex.GetType().Name}: {ex.Message}");
        }
        finally
        {
            lock (Sync)
            {
                if (ReferenceEquals(active, chat)) active = null;
                chat.Stop.Dispose();
            }
        }
    }
}
