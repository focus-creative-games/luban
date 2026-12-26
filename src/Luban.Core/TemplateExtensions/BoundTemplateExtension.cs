using System.Reflection;
using Scriban.Runtime;

namespace Luban.TemplateExtensions;

/// <summary>Expose instance methods with their bound dependencies to Scriban.</summary>
public abstract class BoundTemplateExtension : ScriptObject
{
    protected BoundTemplateExtension()
    {
        foreach (var method in GetType().GetMethods(BindingFlags.Public | BindingFlags.Instance))
        {
            if (
                method.IsSpecialName
                || method.DeclaringType == typeof(ScriptObject)
                || method.DeclaringType == typeof(object)
            )
            {
                continue;
            }
            SetValue(StandardMemberRenamer.Default(method), DynamicCustomFunction.Create(this, method), true);
        }
    }
}
