using OneWare.Essentials.Models;

namespace OneWare.Essentials.Services;

/// <summary>
/// Optional extension for chat services that understand commands such as <c>/remote on</c>. The chat input offers
/// <see cref="GetCommandsAsync" /> while the user types a prompt that starts with <c>/</c>. A command is sent like any
/// other prompt, so the service recognizes and runs it in <see cref="IChatService.SendAsync(string)" />.
/// </summary>
public interface IChatServiceWithCommands : IChatService
{
    /// <summary>The commands the user can run right now. Returns an empty list when there are none.</summary>
    Task<IReadOnlyList<ChatCommandInfo>> GetCommandsAsync(CancellationToken cancellationToken = default);
}
