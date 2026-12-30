namespace DotJazz.Core;

/// <summary>
/// The device did not confirm an operation: an expected report (ACK, echo,
/// chunk reply) never arrived or the read timed out with no data.
///
/// Every write path raises this instead of swallowing the missing reply —
/// previously a command the device never processed could still be reported
/// as a success to callers and to the UI. A cancelled operation throws
/// OperationCanceledException instead: cancellation is not a device failure.
/// </summary>
public sealed class DeviceUnresponsiveException : IOException
{
    public DeviceUnresponsiveException(string message) : base(message) { }
    public DeviceUnresponsiveException(string message, Exception inner) : base(message, inner) { }
}
