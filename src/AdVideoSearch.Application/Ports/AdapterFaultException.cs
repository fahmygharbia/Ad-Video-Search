namespace AdVideoSearch.Application.Ports;

/// <summary>
/// How an adapter raises one of the six faults (design 4.4). Nothing else is thrown out of an
/// adapter: an unexpected exception is a bug, a fault is a classified outcome.
/// </summary>
/// <remarks>
/// Not sealed, so a source can name one fault more precisely than the six-member vocabulary
/// allows while the orchestrator still classifies it by <see cref="Fault"/>. The TikTok adapter's
/// signature refusal is the first such case: it is <c>Changed</c> to the orchestrator and a
/// <c>TikTokSignatureRejectedException</c> to a test or an operator.
/// </remarks>
public class AdapterFaultException : Exception
{
    public AdapterFaultException(AdapterFault fault, string message)
        : base(message) => Fault = fault;

    public AdapterFaultException(AdapterFault fault, string message, Exception innerException)
        : base(message, innerException) => Fault = fault;

    public AdapterFault Fault { get; }
}
