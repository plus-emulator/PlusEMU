using Plus.Database;

namespace Plus.HabboHotel.Navigator;

public interface INavigatorPreferenceStore
{
    NavigatorWindowPreferences? GetWindow(int userId);
    void SaveWindow(int userId, NavigatorWindowPreferences window);
    IReadOnlyList<string> GetCollapsedCategories(int userId);
    void AddCollapsedCategory(int userId, string searchCode);
    void RemoveCollapsedCategory(int userId, string searchCode);
    IReadOnlyDictionary<string, int> GetViewModes(int userId);
    void SetViewMode(int userId, string searchCode, int viewMode);
    IReadOnlyList<NavigatorSavedSearch> GetSavedSearches(int userId);
    void AddSavedSearch(int userId, string searchCode, string filter);
    void DeleteSavedSearch(int userId, int searchId);
}

public sealed class NavigatorPreferenceStore(IDatabase database) : INavigatorPreferenceStore
{
    public NavigatorWindowPreferences? GetWindow(int userId) => throw new NotImplementedException();
    public void SaveWindow(int userId, NavigatorWindowPreferences window) => throw new NotImplementedException();
    public IReadOnlyList<string> GetCollapsedCategories(int userId) => throw new NotImplementedException();
    public void AddCollapsedCategory(int userId, string searchCode) => throw new NotImplementedException();
    public void RemoveCollapsedCategory(int userId, string searchCode) => throw new NotImplementedException();
    public IReadOnlyDictionary<string, int> GetViewModes(int userId) => throw new NotImplementedException();
    public void SetViewMode(int userId, string searchCode, int viewMode) => throw new NotImplementedException();
    public IReadOnlyList<NavigatorSavedSearch> GetSavedSearches(int userId) => throw new NotImplementedException();
    public void AddSavedSearch(int userId, string searchCode, string filter) => throw new NotImplementedException();
    public void DeleteSavedSearch(int userId, int searchId) => throw new NotImplementedException();
}
