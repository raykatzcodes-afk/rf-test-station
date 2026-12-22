namespace GenericTester.Testing;

/// <summary>
/// Instrument drivers block while they talk to hardware. This gives each such call its own thread, so
/// slots testing side by side never use up the thread pool that the web pages and unit replies need.
/// </summary>
public static class Blocking
{
    public static Task<T> Run<T>(Func<T> call) =>
        Task.Factory.StartNew(call, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);

    public static Task Run(Action call) => Run(() => { call(); return true; });
}
