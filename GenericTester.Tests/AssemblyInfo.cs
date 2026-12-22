// Sequence and link tests are timing-sensitive (reply timeouts), so test classes run one after another.
[assembly: CollectionBehavior(DisableTestParallelization = true)]
