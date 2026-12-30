using System.ComponentModel;
using Avalonia.Controls;
using OneWare.Essentials.Enums;
using OneWare.Essentials.Models;

namespace OneWare.Essentials.Services;

public interface IChatService : INotifyPropertyChanged, IAsyncDisposable
{
    /// <summary>
    /// Display name of the chat service.
    /// </summary>
    public string Name { get; }
    /// <summary>
    /// Optional UI extension displayed under the chat input area.
    /// </summary>
    public Control? BottomUiExtension { get; }

    /// <summary>
    /// Optional UI extension displayed above the chat input area (e.g. attachments).
    /// </summary>
    public Control? TopUiExtension => null;

    /// <summary>
    /// Optional UI extension displayed in the footer row beneath the chat input area,
    /// next to the chat service selector (e.g. token usage, approval mode).
    /// </summary>
    public Control? FooterUiExtension => null;

    /// <summary>
    /// Optional UI extension displayed in the chat header, next to the session history button
    /// (e.g. an account/overflow menu).
    /// </summary>
    public Control? HeaderUiExtension => null;

    /// <summary>
    /// When not null, the service cannot be used (e.g. login or subscription required) and the chat is replaced
    /// by a panel describing the blocker. Changes are announced through <see cref="INotifyPropertyChanged"/>.
    /// </summary>
    public ChatServiceBlocker? Blocker => null;

    /// <summary>
    /// Fired when the chat session is reset.
    /// </summary>
    event EventHandler SessionReset;
    /// <summary>
    /// Fired when a chat event is received.
    /// </summary>
    event EventHandler<ChatEvent>? EventReceived;
    /// <summary>
    /// Fired when service status changes.
    /// </summary>
    event EventHandler<StatusEvent>? StatusChanged;
    
    /// <summary>
    /// Initializes the chat service (auth, clients, state).
    /// </summary>
    Task<bool> InitializeAsync();
    /// <summary>
    /// Sends a prompt to the chat service.
    /// </summary>
    Task SendAsync(string prompt);

    /// <summary>
    /// Sends a prompt to the chat service using the given delivery mode.
    /// </summary>
    /// <param name="prompt">The message text.</param>
    /// <param name="mode">
    /// How the message is delivered relative to an in-progress turn. <see cref="ChatSendMode.Steer"/>
    /// injects into the current turn, <see cref="ChatSendMode.Queue"/> runs it after the current turn.
    /// </param>
    /// <remarks>
    /// Default implementation ignores <paramref name="mode"/> and forwards to <see cref="SendAsync(string)"/>,
    /// so existing implementers stay binary-compatible. Implementers that support steering/queueing
    /// should override this.
    /// </remarks>
    Task SendAsync(string prompt, ChatSendMode mode) => SendAsync(prompt);

    /// <summary>
    /// Writes <paramref name="text"/> into the chat input without sending it, so the user can review, edit and send
    /// it.
    /// </summary>
    /// <param name="text">The text to write.</param>
    /// <param name="replaceExisting">
    /// <see langword="true"/> replaces the text already in the input; <see langword="false"/> keeps it and adds
    /// <paramref name="text"/> below it.
    /// </param>
    /// <returns><see langword="false"/> if the service does not support preparing messages.</returns>
    /// <remarks>
    /// Implementers raise <see cref="EventReceived"/> with a <see cref="ChatPrepareMessageEvent"/>. On the registered
    /// service the text goes to the shown chat if it uses this service, otherwise to a new chat. On an instance created
    /// by <see cref="IChatServiceWithParallelSessions.CreateSession"/> it goes to the chat of that instance.
    /// The text is ignored while the chat panel is not loaded; show the panel first to make sure it is.
    /// </remarks>
    bool PrepareMessage(string text, bool replaceExisting = false) => false;

    /// <summary>
    /// Aborts the current request.
    /// </summary>
    Task AbortAsync();

    /// <summary>
    /// Removes the most recently queued message, if the service supports queue management.
    /// </summary>
    Task<bool> RemoveMostRecentQueuedMessageAsync() => Task.FromResult(false);

    /// <summary>
    /// Clears all queued messages, returning whether the service queue was cleared.
    /// </summary>
    Task<bool> ClearQueuedMessagesAsync() => Task.FromResult(false);

    /// <summary>
    /// Attaches raw image data (e.g. from a clipboard paste) to the next message.
    /// Returns <see langword="true"/> if the service accepted the image; <see langword="false"/>
    /// if image attachments are not supported and the caller should fall back to text paste.
    /// </summary>
    bool TryAddImageAttachment(byte[] data, string mimeType, string displayName) => false;

    /// <summary>
    /// Starts a new chat session.
    /// </summary>
    Task NewChatAsync();
}
