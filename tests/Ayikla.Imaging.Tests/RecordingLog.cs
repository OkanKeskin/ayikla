using System.Collections.Concurrent;
using Ayikla.Core;

namespace Ayikla.Imaging.Tests;

public sealed class RecordingLog : IAppLog
{
    public ConcurrentQueue<string> Infos { get; } = new();

    public ConcurrentQueue<string> Warnings { get; } = new();

    public void Info(string message) => Infos.Enqueue(message);

    public void Warn(string message, Exception? exception = null) => Warnings.Enqueue(message);
}
