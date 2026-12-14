namespace AdVideoSearch.Application.Common;

/// <summary>
/// Every refusal this API can return, as a stable machine key. The keys are the contract: a client
/// translates them, so a key is never renamed once it has shipped and never built by joining
/// strings at the call site.
/// </summary>
public static class ErrorCodes
{
    // The session and the account.
    public const string NotSignedIn = "auth.not_signed_in";
    public const string AccountSuspended = "account.suspended";
    public const string AccountForbidden = "account.forbidden";
    public const string CredentialsInvalid = "account.credentials_invalid";
    public const string AccountLockedOut = "account.locked_out";
    public const string EmailNotConfirmed = "account.email_not_confirmed";
    public const string EmailTaken = "account.email_taken";
    public const string WeakPassword = "account.weak_password";
    public const string InvalidEmail = "account.invalid_email";
    public const string SelfSuspension = "account.self_suspension";
    public const string AccountNotFound = "account.not_found";
    public const string ConfirmationInvalid = "confirmation.invalid";

    // The terms gate.
    public const string TermsAcceptanceRequired = "terms.acceptance_required";
    public const string TermsNotAccepted = "terms.not_accepted";
    public const string TermsUnknownDocument = "terms.unknown_document";
    public const string TermsStaleVersion = "terms.stale_version";

    // The search pipeline's own validation.
    public const string SearchInvalid = "search.invalid";

    // The allowance, one key per limit so a client can say which one was hit.
    public const string QuotaSearchesPerHour = "quota.searches_per_hour";
    public const string QuotaSearchesPerDay = "quota.searches_per_day";
    public const string QuotaDownloadsPerDay = "quota.downloads_per_day";
    public const string QuotaConcurrentSearches = "quota.concurrent_searches";
    public const string QuotaConcurrentDownloads = "quota.concurrent_downloads";

    // Downloads and batches.
    public const string DownloadNotAvailable = "download.not_available";
    public const string DownloadNotFound = "download.not_found";
    public const string BatchNotFound = "batch.not_found";
    public const string DownloadCapacityFull = "download.capacity_full";
    public const string BatchEmpty = "batch.empty";
    public const string BatchTooManyItems = "batch.too_many_items";
    public const string BatchNotPausable = "batch.not_pausable";
    public const string BatchNotResumable = "batch.not_resumable";
    public const string BatchNothingToStream = "batch.nothing_to_stream";
    public const string BatchAlreadyDownloading = "batch.already_downloading";
    public const string ThumbnailNotFound = "thumbnail.not_found";

    // Plans and subscriptions.
    public const string PlanNotFound = "plan.not_found";
    public const string PlanCodeTaken = "plan.code_taken";
    public const string PlanInvalid = "plan.invalid";
    public const string PlanCodeImmutable = "plan.code_immutable";
    public const string PlanFreePlanRequired = "plan.free_plan_required";
    public const string PlanFreePlanPriced = "plan.free_plan_price";
    public const string SubscriptionPlanInactive = "subscription.plan_inactive";
    public const string SubscriptionInvalidPeriod = "subscription.invalid_period";
    public const string SubscriptionNotFound = "subscription.not_found";
}
