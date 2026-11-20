namespace Notification.Worker;

public enum DeliveryProcessingResult
{
    Acknowledged,
    Retry,
    Rejected
}
