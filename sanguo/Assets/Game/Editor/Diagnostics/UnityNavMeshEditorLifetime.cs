using Sanguo.Navigation;
using UnityEditor;

namespace Sanguo.Editor
{
    [InitializeOnLoad]
    internal static class UnityNavMeshEditorLifetime
    {
        static UnityNavMeshEditorLifetime()
        {
            AssemblyReloadEvents.beforeAssemblyReload += UnityNavMeshWorld.ReleaseAllGeneratedNavigation;
            EditorApplication.quitting += UnityNavMeshWorld.ReleaseAllGeneratedNavigation;
        }
    }
}
