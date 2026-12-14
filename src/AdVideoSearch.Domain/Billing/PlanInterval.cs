namespace AdVideoSearch.Domain.Billing;

/// <summary>
/// How often a plan is charged. Nothing is charged yet: the interval is part of the plan because a
/// plan a buyer is offered has to say what it costs and over what period, and a price without an
/// interval is not a price.
/// </summary>
public enum PlanInterval
{
    Month,
    Year,
}
