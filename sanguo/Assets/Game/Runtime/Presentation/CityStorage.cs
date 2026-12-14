using UnityEngine;

namespace Sanguo.Presentation
{
    public interface ICityStorage
    {
        bool HasKey(string key);
        string GetString(string key);
        void SetString(string key, string value);
        void Save();
    }

    public sealed class CityStorage : ICityStorage
    {
        private static readonly CityStorage Preferences = new();
        public static ICityStorage Current { get; private set; } = Preferences;

#if UNITY_EDITOR
        public static int PreferenceAccesses { get; private set; }

        public static ICityStorage SwapForTests(ICityStorage replacement)
        {
            var previous = Current;
            Current = replacement ?? throw new System.ArgumentNullException(nameof(replacement));
            return previous;
        }
#endif

        [System.Diagnostics.Conditional("UNITY_EDITOR")]
        private static void Count()
        {
#if UNITY_EDITOR
            PreferenceAccesses++;
#endif
        }

        public bool HasKey(string key)
        {
            Count();
            return PlayerPrefs.HasKey(key);
        }

        public string GetString(string key)
        {
            Count();
            return PlayerPrefs.GetString(key);
        }

        public void SetString(string key, string value)
        {
            Count();
            PlayerPrefs.SetString(key, value);
        }

        public void Save()
        {
            Count();
            PlayerPrefs.Save();
        }
    }
}
