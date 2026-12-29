namespace Dispatch.Api.Infrastructure.Messaging;

/// <summary>
/// Runs a message handler's work in a dependency-injection scope of its own.
/// </summary>
/// <remarks>
/// Wolverine compiles handler code into an assembly of its own, which sees only public types, and
/// refuses a handler that asks for <see cref="IServiceProvider"/> (its service location policy). The
/// app's services are internal, so a public handler takes the public <see cref="IServiceScopeFactory"/>
/// and resolves them here.
/// </remarks>
public static class MessageScope
{
    public static async Task RunAsync(IServiceScopeFactory scopes, Func<IServiceProvider, Task> work)
    {
        await using var scope = scopes.CreateAsyncScope();
        await work(scope.ServiceProvider);
    }
}
