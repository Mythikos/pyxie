namespace Pyxie.Data.Services.Results;

/// <summary>A refusal a caller can act on, beyond showing its message.</summary>
public enum ServiceRefusal
{
	/// <summary>The operation succeeded, or only its message says why it failed.</summary>
	None,

	/// <summary>The challenger role would be taken from another agent than the caller meant, or losing the challenger would change cards other than the caller confirmed. Nothing was changed; look again and ask again.</summary>
	ChallengerRemovalNotConfirmed,
}
