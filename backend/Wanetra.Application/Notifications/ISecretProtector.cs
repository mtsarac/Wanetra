namespace Wanetra.Application.Notifications;

public interface ISecretProtector
{
    bool IsProtected(string value);

    string Protect(string plaintext);

    string Unprotect(string protectedValue);
}
