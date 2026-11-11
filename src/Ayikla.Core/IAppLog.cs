namespace Ayikla.Core;

/// <summary>Kullanıcıya gösterilmeyen ama sorun incelerken gereken bilgiler için basit günlük.</summary>
public interface IAppLog
{
    void Info(string message);

    void Warn(string message, Exception? exception = null);
}

public sealed class NullAppLog : IAppLog
{
    public static NullAppLog Instance { get; } = new();

    public void Info(string message)
    {
    }

    public void Warn(string message, Exception? exception = null)
    {
    }
}
