namespace Mitsuki.NameOverrideTool
{
    /// <summary>
    /// 「適用」時に専用フォルダへ書き出されるスクリプトのテンプレート。
    /// 書き出されたスクリプトはこのツール(ウィンドウ)に依存せず単体で動作する。
    /// </summary>
    internal static class NameOverrideTemplates
    {
        
        

        public const string ClassPlaceholder = "__CLASS__";

        public const string Component = @"using UnityEngine;

namespace Mitsuki.NameOverride
{
    /// <summary>
    /// VRChatアップロード(ビルド)時だけ、このオブジェクトの名前を overrideName に変更し、
    /// 終了後に元の名前へ戻すコンポーネント。
    /// 実際の処理は Editor/__CLASS__Hook.cs が行う。
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu(""Mitsuki/item/__CLASS__"")]
    public class __CLASS__ : MonoBehaviour
#if VRC_SDK_VRCSDK3
        , VRC.SDKBase.IEditorOnly // VRChat検証の「removed by the client」警告の対象外にする(ビルド時に自動で除去される)
#endif
    {
        // 名前は専用ウィンドウ(Tools/Mitsuki/Upload Name Override)からのみ編集する
        [HideInInspector]
        public string overrideName = """";

        [HideInInspector] public string originalName = """";
        [HideInInspector] public bool applied;

        public void ApplyOverride()
        {
            if (applied || string.IsNullOrEmpty(overrideName)) return;
            originalName = gameObject.name;
            gameObject.name = overrideName;
            applied = true;
        }

        public void RestoreOverride()
        {
            if (!applied) return;
            gameObject.name = originalName;
            applied = false;
        }
    }
}
";

        public const string Hook = @"#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Mitsuki.NameOverride
{
#if VRC_SDK_VRCSDK3
    /// <summary>
    /// アバタービルド直前に名前を変更し、ビルド終了後(成功/失敗問わず)に元へ戻す。
    /// </summary>
    public class __CLASS__Hook : VRC.SDKBase.Editor.BuildPipeline.IVRCSDKBuildRequestedCallback,
        VRC.SDKBase.Editor.BuildPipeline.IVRCSDKPreprocessAvatarCallback,
        VRC.SDKBase.Editor.BuildPipeline.IVRCSDKPostprocessAvatarCallback
    {
        // 他の処理(NDMF、EditorOnlyコンポーネントの除去等)より先に名前を変えておく
        public int callbackOrder => -100000;

        static readonly List<__CLASS__> Applied = new List<__CLASS__>();

        // ビルド要求時: アバターのコンポーネントが除去される前に、開いているシーン全体の名前を変更する
        public bool OnBuildRequested(VRC.SDKBase.Editor.BuildPipeline.VRCSDKRequestedBuildType requestedBuildType)
        {
            if (requestedBuildType != VRC.SDKBase.Editor.BuildPipeline.VRCSDKRequestedBuildType.Avatar) return true;
            for (int i = 0; i < SceneManager.sceneCount; i++)
            {
                var scene = SceneManager.GetSceneAt(i);
                if (!scene.isLoaded) continue;
                foreach (var root in scene.GetRootGameObjects())
                    ApplyAll(root);
            }
            return true;
        }

        public bool OnPreprocessAvatar(GameObject avatarGameObject)
        {
            ApplyAll(avatarGameObject);
            return true;
        }

        static void ApplyAll(GameObject root)
        {
            foreach (var c in root.GetComponentsInChildren<__CLASS__>(true))
            {
                c.ApplyOverride();
                if (c.applied && !Applied.Contains(c)) Applied.Add(c);
            }
        }

        public void OnPostprocessAvatar()
        {
            foreach (var c in Applied)
                if (c != null) c.RestoreOverride();
            Applied.Clear();
        }
    }
#endif

    /// <summary>
    /// 名前は読み取り専用で表示し、編集は専用ウィンドウへ誘導するインスペクター。
    /// </summary>
    [CustomEditor(typeof(__CLASS__))]
    internal class __CLASS__Inspector : Editor
    {
        public override void OnInspectorGUI()
        {
            var c = (__CLASS__)target;
            using (new EditorGUI.DisabledScope(true))
                EditorGUILayout.TextField(""アップロード時の名前"", c.overrideName);
        }
    }
    /// <summary>
    /// ビルド失敗・クラッシュ等で名前が戻らなかった場合の保険。
    /// エディタ起動/スクリプト再読み込み時に、残っている変更を元へ戻す。
    /// </summary>
    internal static class __CLASS__Recovery
    {
        [InitializeOnLoadMethod]
        static void Init()
        {
            EditorApplication.delayCall += () =>
            {
                if (EditorApplication.isPlayingOrWillChangePlaymode) return;
                for (int i = 0; i < SceneManager.sceneCount; i++)
                {
                    var scene = SceneManager.GetSceneAt(i);
                    if (!scene.isLoaded) continue;
                    foreach (var root in scene.GetRootGameObjects())
                        foreach (var c in root.GetComponentsInChildren<__CLASS__>(true))
                            if (c.applied) c.RestoreOverride();
                }
            };
        }
    }
}
#endif
";
    }
}


