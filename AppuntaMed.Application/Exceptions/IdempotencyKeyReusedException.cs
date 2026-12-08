namespace AppuntaMed.Application.Exceptions
{
	public class IdempotencyKeyReusedException(string message) : Exception(message)
	{
	}
}
