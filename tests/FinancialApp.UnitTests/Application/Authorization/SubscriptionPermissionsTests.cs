using FinancialApp.Application.Common.Authorization;
using FinancialApp.Domain.Billing;

namespace FinancialApp.UnitTests.Application.Authorization;

public sealed class SubscriptionPermissionsTests
{
    [Theory]
    [InlineData(SubscriptionAccess.Full, Permission.TransactionsWrite, true)]
    [InlineData(SubscriptionAccess.ReadOnly, Permission.TransactionsWrite, false)]
    [InlineData(SubscriptionAccess.ReadOnly, Permission.WorkspaceView, true)]
    [InlineData(SubscriptionAccess.ReadOnly, Permission.BillingManage, true)]
    [InlineData(SubscriptionAccess.ReadOnly, Permission.DataExport, true)]
    [InlineData(SubscriptionAccess.Blocked, Permission.WorkspaceView, false)]
    [InlineData(SubscriptionAccess.Blocked, Permission.BillingManage, true)]
    [InlineData(SubscriptionAccess.Blocked, Permission.DataExport, true)]
    [InlineData(SubscriptionAccess.Blocked, Permission.SubscriptionView, true)]
    public void Access_level_limits_what_can_be_done(SubscriptionAccess access, Permission permission, bool expected) =>
        SubscriptionPermissions.Allows(access, permission).ShouldBe(expected);
}
