using System;
using System.Collections.Generic;
using System.IO;

using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Island.Core.Events;


namespace Island.App.Providers;

internal static partial class LogitechBattery
{
    internal static async Task ReadReceiver(Stream io, int input, int output, string kind, List<DeviceBattery> devices, CancellationToken token)
    {
        var protocol = new Client(io, input, output);
        int countBefore = devices.Count;
        for (byte slot = 1; slot <= 6 && !token.IsCancellationRequested; slot++)
        {
            var page = await protocol.FeatureAsync(slot, 0x1004, token);
            byte level;
            if (page > 0 && await protocol.CallAsync(slot, page, 0, [], token) is { } capabilities
                && (capabilities[5] & 2) != 0
                && await protocol.CallAsync(slot, page, 1, [], token) is { } status)
            {
                level = status[4];
            }
            else
            {
                page = await protocol.FeatureAsync(slot, 0x1000, token);
                if (page == 0 || await protocol.CallAsync(slot, page, 0, [], token) is not { } old) continue;
                level = old[4];
            }
            if (level > 100) continue;
            var name = await protocol.NameAsync(slot, token) ?? $"罗技设备 {slot}";
            devices.Add(new DeviceBattery(name, $"{level}%", level <= 20, level, kind));
        }
        if (devices.Count == countBefore)
            devices.Add(new DeviceBattery(kind, "未知", false, Connection: "USB 接收器"));
    }

    // HID++ 2.0 只发送特性查询、设备名称和电量读取请求。
    private sealed class Client(Stream io, int receiveSize, int sendSize)
    {
        private byte _client = 1;

        public async Task<byte> FeatureAsync(byte slot, int feature, CancellationToken token)
        {
            var response = await CallAsync(slot, 0, 0, [(byte)(feature >> 8), (byte)feature], token);
            return response is null ? (byte)0 : response[4];
        }

        public async Task<string?> NameAsync(byte slot, CancellationToken token)
        {
            byte page = await FeatureAsync(slot, 5, token);
            if (page == 0 || await CallAsync(slot, page, 0, [], token) is not { } size || size[4] is 0 or > 64) return null;
            var name = new List<byte>();
            while (name.Count < size[4])
            {
                if (await CallAsync(slot, page, 1, [(byte)name.Count], token) is not { } chunk) break;
                int count = Math.Min(size[4] - name.Count, chunk[0] == 0x10 ? 3 : 16);
                name.AddRange(chunk.AsSpan(4, count).ToArray());
            }
            return name.Count == size[4] ? Encoding.UTF8.GetString(name.ToArray()).Trim('\0', ' ') : null;
        }

        public async Task<byte[]?> CallAsync(byte slot, byte feature, byte function, byte[] arguments, CancellationToken token)
        {
            using var requestTimeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            // Bolt 中的休眠外设唤醒可能超过半秒。短超时会稳定漏掉已连接的设备。
            requestTimeout.CancelAfter(TimeSpan.FromMilliseconds(1200));
            var request = new byte[sendSize];
            request[0] = 0x11;
            request[1] = slot;
            request[2] = feature;
            _client = (byte)(_client % 15 + 1);
            request[3] = (byte)((function << 4) | _client);
            arguments.CopyTo(request, 4);
            try
            {
                await io.WriteAsync(request, requestTimeout.Token);
                var reply = new byte[receiveSize];
                while (await io.ReadAsync(reply, requestTimeout.Token) is var length && length >= 7)
                {
                    if (reply[0] is not (0x10 or 0x11) || reply[1] != slot) continue;
                    if (reply[2] is 0xFF or 0x8F && reply[3] == feature && reply[4] == request[3]) return null;
                    if (reply[2] == feature && reply[3] == request[3]) return reply;
                }
            }
            catch (OperationCanceledException) when (!token.IsCancellationRequested) { }
            catch (IOException) { }
            catch (TimeoutException) { }
            return null;
        }
    }

}
