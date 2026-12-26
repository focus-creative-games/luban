using System.Reflection;

namespace Luban.CustomBehaviour;

/// <summary>Constructor injection at behaviour creation; behaviours never receive a service locator.</summary>
public static class BehaviourActivator
{
    public static object Create(Type type, params object[] dependencies)
    {
        var matches = type.GetConstructors()
            .Select(c => new { Constructor = c, Parameters = c.GetParameters() })
            .Where(c => c.Parameters.All(p => dependencies.Count(d => p.ParameterType.IsInstanceOfType(d)) == 1))
            .OrderByDescending(c => c.Parameters.Length)
            .ToList();
        if (matches.Count == 0 || matches.Count > 1 && matches[0].Parameters.Length == matches[1].Parameters.Length)
        {
            throw new InvalidOperationException(
                $"Behaviour {type.FullName} needs one unambiguous constructor matching its supplied dependencies."
            );
        }
        var match = matches[0];
        try
        {
            return match.Constructor.Invoke(
                match.Parameters.Select(p => dependencies.Single(p.ParameterType.IsInstanceOfType)).ToArray()
            );
        }
        catch (TargetInvocationException e) when (e.InnerException != null)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(e.InnerException).Throw();
            throw;
        }
    }
}
