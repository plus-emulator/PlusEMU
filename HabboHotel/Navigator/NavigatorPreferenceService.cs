using Plus.HabboHotel.GameClients;

namespace Plus.HabboHotel.Navigator;

public interface INavigatorPreferenceService
{
    void AddSavedSearch(GameClient session, string searchCode, string filter);
    void DeleteSavedSearch(GameClient session, int searchId);
    void SaveWindow(GameClient session, NavigatorWindowPreferences window);
    void SetViewMode(GameClient session, string searchCode, int viewMode);
    void AddCollapsedCategory(GameClient session, string searchCode);
    void RemoveCollapsedCategory(GameClient session, string searchCode);
}

public sealed class NavigatorPreferenceService(INavigatorPreferenceStore store) : INavigatorPreferenceService
{
    public void AddSavedSearch(GameClient session, string searchCode, string filter) => throw new NotImplementedException();
    public void DeleteSavedSearch(GameClient session, int searchId) => throw new NotImplementedException();
    public void SaveWindow(GameClient session, NavigatorWindowPreferences window) => throw new NotImplementedException();
    public void SetViewMode(GameClient session, string searchCode, int viewMode) => throw new NotImplementedException();
    public void AddCollapsedCategory(GameClient session, string searchCode) => throw new NotImplementedException();
    public void RemoveCollapsedCategory(GameClient session, string searchCode) => throw new NotImplementedException();
}
