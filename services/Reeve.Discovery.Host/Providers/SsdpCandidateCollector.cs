using System.Net;
using Reeve.Discovery.Contracts;

namespace Reeve.Discovery.Host.Providers;

// The SSDP candidates of one scan, across all its rounds and search targets. It holds at most capacity candidates,
// and at most perAddressCapacity from any one responding address, so the scan never reports an unbounded number of
// candidates and a single address cannot fill it. A host answering from several addresses, or forging source
// addresses, can still fill it.
internal sealed class SsdpCandidateCollector(int capacity, int perAddressCapacity)
{
    private readonly Dictionary<string, DiscoveryCandidateEnvelope> _candidates = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<IPAddress, int> _perAddress = [];

    public int Count => _candidates.Count;

    public IReadOnlyCollection<DiscoveryCandidateEnvelope> Candidates => _candidates.Values;

    public int Rejected { get; private set; }

    // Returns true when the candidate is new and was added; false when it is already known or over a limit.
    public bool TryAdd(DiscoveryCandidateEnvelope envelope, IPAddress source)
    {
        if (_candidates.ContainsKey(envelope.Identifier))
        {
            return false;
        }

        var fromSource = _perAddress.GetValueOrDefault(source);
        if (_candidates.Count >= capacity || fromSource >= perAddressCapacity)
        {
            Rejected++;
            return false;
        }

        _candidates.Add(envelope.Identifier, envelope);
        _perAddress[source] = fromSource + 1;
        return true;
    }
}
