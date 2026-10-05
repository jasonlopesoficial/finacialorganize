using FinancialApp.Domain.Common;

namespace FinancialApp.Domain.Workspaces;

/// <summary>Erros de negócio de workspaces, membros e convites (códigos estáveis).</summary>
public static class WorkspaceErrors
{
    public static readonly Error OnlyOwnerDeletes = Error.Forbidden("Workspace.OnlyOwnerDeletes", "Só o dono pode excluir o espaço ou cancelar a exclusão.");
    public static readonly Error DeletionAlreadyRequested = Error.Conflict("Workspace.DeletionAlreadyRequested", "A exclusão deste espaço já foi pedida.");
    public static readonly Error NoDeletionRequested = Error.Conflict("Workspace.NoDeletionRequested", "Este espaço não está com exclusão pendente.");
    public static readonly Error PendingDeletion = Error.Forbidden("Workspace.PendingDeletion", "Este espaço está com exclusão agendada. Só o dono pode cancelar a exclusão.");
    public static readonly Error DeletionConfirmationMismatch = Error.Validation("Workspace.DeletionConfirmationMismatch", "Digite o nome do espaço exatamente como aparece para confirmar.");
    public static readonly Error OnlyOwnerTransfers = Error.Forbidden("Workspace.OnlyOwnerTransfers", "Só o dono pode transferir a propriedade do espaço.");
    public static readonly Error TransferNeedsAdmin = Error.Validation("Workspace.TransferNeedsAdmin", "A propriedade só pode ir para um administrador do espaço. Torne a pessoa administradora antes.");
    public static readonly Error NoPendingTransfer = Error.NotFound("Workspace.NoPendingTransfer", "Não há transferência de propriedade pendente para você neste espaço.");

    public static readonly Error InvalidName = Error.Validation("Workspace.InvalidName", "O nome deve ter entre 2 e 60 caracteres.");
    public static readonly Error IndividualCannotInvite = Error.Conflict("Workspace.IndividualCannotInvite", "Finanças individuais não permitem convidar pessoas. Converta para Finanças Familiares.");
    public static readonly Error MemberLimitReached = Error.Conflict("Workspace.MemberLimitReached", $"O limite de {Workspace.MaxMembers} membros (incluindo convites pendentes) foi atingido.");
    public static readonly Error AlreadyMember = Error.Conflict("Workspace.AlreadyMember", "Esta pessoa já é membro do workspace.");
    public static readonly Error MemberNotFound = Error.NotFound("Workspace.MemberNotFound", "Membro não encontrado.");
    public static readonly Error OwnerIsImmutable = Error.Conflict("Workspace.OwnerIsImmutable", "O proprietário não pode ser removido nem ter o papel alterado.");
    public static readonly Error CannotChangeOwnRole = Error.Conflict("Workspace.CannotChangeOwnRole", "Ninguém pode alterar o próprio papel.");
    public static readonly Error OwnerRoleNotAssignable = Error.Validation("Workspace.OwnerRoleNotAssignable", "O papel de proprietário não pode ser atribuído desta forma.");
    public static readonly Error OnlyOwnerManagesAdmins = Error.Forbidden("Workspace.OnlyOwnerManagesAdmins", "Somente o proprietário gerencia administradores.");
    public static readonly Error CannotDowngradeWithMembers = Error.Conflict("Workspace.CannotDowngradeWithMembers", "Só é possível voltar para Finanças Individuais com um único membro.");

    public static readonly Error InvitationNotPending = Error.Conflict("Invitation.NotPending", "Este convite não é mais válido.");
    public static readonly Error InvitationExpired = Error.Conflict("Invitation.Expired", "Este convite expirou.");
    public static readonly Error InvitationEmailMismatch = Error.Forbidden("Invitation.EmailMismatch", "Este convite foi enviado para outro e-mail. Entre com o e-mail convidado.");
    public static readonly Error InvitationAlreadyPending = Error.Conflict("Invitation.AlreadyPending", "Já existe um convite pendente para este e-mail.");
}
