namespace Plus;

public interface IPlusEnvironment
{
    Task<bool> Start(bool restarting = false);
}
