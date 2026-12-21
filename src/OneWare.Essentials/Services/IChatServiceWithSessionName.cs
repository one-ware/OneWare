namespace OneWare.Essentials.Services;

/// <summary>
/// Optional extension for chat services whose sessions have a name others can see, for example other chats that list
/// and message each other. The chat panel reports the title of the chat whenever it changes.
/// </summary>
public interface IChatServiceWithSessionName : IChatService
{
    /// <summary>
    /// Names the current session, and the sessions that follow, after the chat's title. An empty name means the chat
    /// has no title yet.
    /// </summary>
    void SetSessionName(string name);
}
