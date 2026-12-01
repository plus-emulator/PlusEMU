namespace Plus.Utilities.DependencyInjection;

/// <summary>Marks a class that code creates by hand. The container does not register it, even when it implements a service interface.</summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class NotInjectedAttribute : Attribute;
