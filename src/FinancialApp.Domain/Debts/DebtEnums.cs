namespace FinancialApp.Domain.Debts;

/// <summary>Tipos de dívida (BR-DEBT-001).</summary>
public enum DebtType
{
    CreditCard,
    PersonalLoan,
    PayrollLoan,
    VehicleFinancing,
    RealEstateFinancing,
    Overdraft,
    Personal,
    Tax,
    Other,
}

/// <summary>Sistema de amortização: define a parcela projetada (docs/15 §1.4).</summary>
public enum AmortizationSystem
{
    Unknown,
    Price,
    Sac,
    None,
}

public enum DebtStatus
{
    Active,
    PaidOff,
}
