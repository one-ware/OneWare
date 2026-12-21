namespace OneWare.Essentials.Services;

/// <summary>
/// Optional extension for chat services whose sessions other chats can list and message. The chat panel reports the
/// chat's title as the session's name, keeps recently used chats loaded while they can be reached, and tells the
/// service when no chat shows its session anymore.
/// </summary>
public interface IChatServiceWithPeerSessions : IChatService
{
    /// <summary>
    /// Whether other chats can reach this service's sessions right now. The chat panel then keeps recently used idle
    /// chats loaded instead of unloading them when they are left, so they stay reachable.
    /// </summary>
    bool IsReachableByOtherChats { get; }

    /// <summary>
    /// Names the current session, and the sessions that follow, after the chat's title. An empty name means the chat
    /// has no title yet.
    /// </summary>
    void SetSessionName(string name);

    /// <summary>
    /// Whether a chat shows this service instance. A session no chat shows is hidden from other chats, because
    /// nothing would show the messages they send it.
    /// </summary>
    void SetAttached(bool attached);
}
