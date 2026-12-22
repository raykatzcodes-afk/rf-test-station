namespace Instruments.Transport;

/// <summary>
/// A byte pipe to an instrument. Drivers are written against this, so the same driver code runs on
/// a real COM port and, in tests, against a fake that speaks the instrument's protocol.
/// </summary>
public interface ISerialTransport : IDisposable
{
    string Name { get; }
    bool IsOpen { get; }
    /// <exception cref="InstrumentException">The port does not exist or is in use.</exception>
    void Open();
    void Close();
    void Write(byte[] data);
    /// <summary>Reads what has arrived, waiting up to the timeout for the first byte.</summary>
    /// <returns>Bytes read; 0 when nothing arrived in time.</returns>
    int Read(byte[] buffer, int timeoutMs);
}

/// <summary>An instrument could not be reached or gave an answer that makes no sense.</summary>
public class InstrumentException : Exception
{
    public InstrumentException(string message, Exception? inner = null) : base(message, inner) { }
}
