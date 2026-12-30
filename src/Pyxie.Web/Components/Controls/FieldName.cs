using System.Linq.Expressions;

namespace Pyxie.Web.Components.Controls;

/// <summary>Names a field after what it is bound to, such as <c>_model.Name</c>.</summary>
internal static class FieldName
{
	/// <summary>Gets the name of a field.</summary>
	/// <typeparam name="TValue">The type of the field's value.</typeparam>
	/// <param name="binding">The expression the field is bound to, or <see langword="null"/> when it is not bound.</param>
	/// <returns>The path of members the expression reads, or <see langword="null"/> when it reads none.</returns>
	public static string? Of<TValue>(Expression<Func<TValue>>? binding)
	{
		Stack<string> members = new();
		for (Expression? part = binding?.Body; part is MemberExpression member; part = member.Expression)
		{
			members.Push(member.Member.Name);
		}

		return members.Count == 0 ? null : string.Join('.', members);
	}
}
