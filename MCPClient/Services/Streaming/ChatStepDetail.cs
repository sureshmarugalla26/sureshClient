namespace MCPClient.API.Services.Streaming;

/// <summary>
/// Base of every <c>step</c> detail. It closes the allow-list: the sink's step methods accept only
/// this type, and its four sealed records hold no dictionary, <c>JsonElement</c> or free-text field.
/// </summary>
public abstract record ChatStepDetail;
