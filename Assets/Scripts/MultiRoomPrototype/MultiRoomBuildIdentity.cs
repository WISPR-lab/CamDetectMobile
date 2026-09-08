using System;
using System.Linq;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace CamDetect.MultiRoomPrototype
{
    /// <summary>Build metadata embedded into the generated player scene, never inferred from a UI label.</summary>
    [Serializable]
    public class MultiRoomBuildIdentityData
    {
        public string build_id;
        public string git_commit;
        public string scene;
        public string mode;
        public string stage;
        public string application_id;
        public string version_name;
        public int version_code;
        public string apk_path;
        public string built_utc;
    }

    [DisallowMultipleComponent]
    public sealed class MultiRoomBuildIdentity : MonoBehaviour
    {
        [SerializeField] private MultiRoomBuildIdentityData identity;

        public static MultiRoomBuildIdentityData Current
        {
            get
            {
                var scene = SceneManager.GetActiveScene();
                var identities = scene.IsValid() && scene.isLoaded
                    ? scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<MultiRoomBuildIdentity>(true)).ToArray()
                    : Array.Empty<MultiRoomBuildIdentity>();
                if (identities.Length == 1 && identities[0].identity != null)
                    return JsonUtility.FromJson<MultiRoomBuildIdentityData>(JsonUtility.ToJson(identities[0].identity));
                return new MultiRoomBuildIdentityData
                {
                    build_id = identities.Length > 1 ? "invalid-multiple-identities" : "unbuilt-editor",
                    git_commit = "unavailable", scene = scene.path, mode = "Unattested", stage = "Unattested",
                    application_id = Application.identifier, version_name = Application.version,
                    version_code = 0, apk_path = "", built_utc = ""
                };
            }
        }

#if UNITY_EDITOR
        public void ConfigureForBuild(MultiRoomBuildIdentityData value)
        {
            if (value == null || string.IsNullOrWhiteSpace(value.build_id))
                throw new ArgumentException("Generated build identity is required.", nameof(value));
            identity = JsonUtility.FromJson<MultiRoomBuildIdentityData>(JsonUtility.ToJson(value));
        }
#endif
    }
}
