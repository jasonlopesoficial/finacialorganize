namespace FinancialApp.Web.Components.DesignSystem;

/// <summary>
/// Avisos flutuantes de confirmação (escopo do circuito). As páginas publicam; o <c>AppToaster</c> do layout exibe com o
/// SfToast. Erros continuam na própria página, porque precisam ficar visíveis até serem resolvidos.
/// </summary>
public sealed class ToastService
{
    public event Action<string>? Shown;

    public void Show(string text) => Shown?.Invoke(text);
}
