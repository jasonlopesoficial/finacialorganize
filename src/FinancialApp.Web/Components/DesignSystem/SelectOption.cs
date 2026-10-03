namespace FinancialApp.Web.Components.DesignSystem;

/// <summary>Opção do <see cref="AppSelect{TValue}"/>. <paramref name="Group"/> agrupa sob um título; <paramref name="Color"/> mostra um ponto colorido.</summary>
public sealed record SelectOption<TValue>(TValue Value, string Label, string? Group = null, string? Color = null, string? Hint = null, bool Disabled = false);
