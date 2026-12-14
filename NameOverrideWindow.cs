using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Mitsuki.NameOverrideTool
{
    /// <summary>
    /// アップロード時の名前変更コンポーネントを設定するウィンドウ。
    /// 「適用」すると、オブジェクトごとに「オブジェクト名と同名のスクリプト/クラス」の専用フォルダが作られ、
    /// そのコンポーネントが追加される。コンポーネントとビルドフックはこのウィンドウが無くても単体で動作する。
    /// 既に付いているコンポーネントの編集・削除もこのウィンドウから行える。
    /// </summary>
    public class NameOverrideWindow : EditorWindow
    {
        const string ComponentNamespace = "Mitsuki.NameOverride";
        const string NameField = "overrideName";
        const string PendingKey = "Mitsuki.NameOverrideTool.Pending";
        const string LastFolderKey = "Mitsuki.NameOverrideTool.LastFolder";

        [Serializable]
        class Entry
        {
            public GameObject target;
            public string newName = "";
        }

        [SerializeField] List<Entry> entries = new List<Entry>();
        Vector2 scroll;

        [MenuItem("Tools/Mitsuki/Upload Name Override")]
        static void Open()
        {
            var w = GetWindow<NameOverrideWindow>("Name Override");
            w.minSize = new Vector2(420, 300);
        }

        // ---------------- 型 ----------------

        static bool IsOverrideType(Type t)
        {
            return t != null && t.Namespace == ComponentNamespace
                   && typeof(MonoBehaviour).IsAssignableFrom(t)
                   && t.GetField(NameField) != null;
        }

        static Type FindType(string className)
        {
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                var t = asm.GetType(ComponentNamespace + "." + className, false);
                if (IsOverrideType(t)) return t;
            }
            return null;
        }

        static MonoBehaviour GetOverrideComponent(GameObject go)
        {
            if (go == null) return null;
            foreach (var c in go.GetComponents<MonoBehaviour>())
                if (c != null && IsOverrideType(c.GetType())) return c;
            return null;
        }

        /// <summary>オブジェクト名から、有効なC#識別子(=ファイル名/クラス名)を作る。</summary>
        static string MakeClassName(string objectName)
        {
            var sb = new StringBuilder();
            foreach (var ch in objectName)
                sb.Append(char.IsLetterOrDigit(ch) || ch == '_' ? ch : '_');
            string n = sb.ToString();
            if (n.Length == 0) n = "NameOverride";
            if (char.IsDigit(n[0])) n = "_" + n;

            // C#キーワード、または UnityEngine/UnityEditor/System の型名と衝突する場合は接尾辞を付ける
            var provider = System.CodeDom.Compiler.CodeDomProvider.CreateProvider("C#");
            bool clash = !provider.IsValidIdentifier(n);
            if (!clash)
            {
                foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
                {
                    if (asm.GetType("UnityEngine." + n, false) != null ||
                        asm.GetType("UnityEditor." + n, false) != null ||
                        asm.GetType("System." + n, false) != null)
                    { clash = true; break; }
                }
            }
            if (clash) n += "_NameOverride";
            return n;
        }

        // ---------------- インストール ----------------

        /// <summary>保存先(Assets相対)を選択させる。キャンセル時は null。</summary>
        static string PickParentFolder()
        {
            string start = EditorPrefs.GetString(LastFolderKey, "");
            if (string.IsNullOrEmpty(start) || !Directory.Exists(start)) start = Application.dataPath;

            string picked = EditorUtility.OpenFolderPanel(
                "コンポーネント専用フォルダの保存先を選択 (Assets内)", start, "");
            if (string.IsNullOrEmpty(picked)) return null;

            picked = picked.Replace('\\', '/');
            string dataPath = Application.dataPath.Replace('\\', '/');
            if (picked != dataPath && !picked.StartsWith(dataPath + "/"))
            {
                EditorUtility.DisplayDialog("Name Override", "Assets フォルダ内を選択してください。", "OK");
                return null;
            }
            EditorPrefs.SetString(LastFolderKey, picked);
            return picked == dataPath ? "Assets" : "Assets" + picked.Substring(dataPath.Length);
        }

        /// <summary>parent/className/ にコンポーネントと Editor/フック を書き出す。</summary>
        static void InstallComponent(string parent, string className)
        {
            string root = parent + "/" + className;
            string editorDir = root + "/Editor";
            // AssetDatabase.CreateFolder は ' などを含むパスで失敗することがあるため、直接作成する
            Directory.CreateDirectory(ToFullPath(editorDir));

            WriteScript(root + "/" + className + ".cs",
                NameOverrideTemplates.Component.Replace(NameOverrideTemplates.ClassPlaceholder, className));
            WriteScript(editorDir + "/" + className + "Hook.cs",
                NameOverrideTemplates.Hook.Replace(NameOverrideTemplates.ClassPlaceholder, className));
        }

        static string ToFullPath(string assetPath)
        {
            return Path.GetFullPath(Path.Combine(Application.dataPath, "..", assetPath));
        }

        static void WriteScript(string assetPath, string content)
        {
            File.WriteAllText(ToFullPath(assetPath), content, new UTF8Encoding(false));
        }

        // ---------------- GUI ----------------

        void OnEnable()
        {
            if (entries.Count == 0) LoadFromScene();
        }

        void OnGUI()
        {
            EditorGUILayout.HelpBox(
                "オブジェクトとアップロード時の名前を設定して「適用」すると、オブジェクト名と同名のコンポーネントが追加されます。\n" +
                "アップロード中のみ名前が変わり、終了後に元へ戻ります。",
                MessageType.Info);

            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("選択中のオブジェクトを追加"))
                    AddSelection();
                if (GUILayout.Button("シーンから読み込み", GUILayout.Width(130)))
                    LoadFromScene();
            }

            scroll = EditorGUILayout.BeginScrollView(scroll);
            int remove = -1;
            int removeComp = -1;
            for (int i = 0; i < entries.Count; i++)
            {
                var e = entries[i];
                var comp = GetOverrideComponent(e.target);
                using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                {
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        e.target = (GameObject)EditorGUILayout.ObjectField(e.target, typeof(GameObject), true);
                        if (comp != null) GUILayout.Label("[" + comp.GetType().Name + "]", GUILayout.ExpandWidth(false));
                        if (GUILayout.Button("×", GUILayout.Width(24))) remove = i;
                    }
                    e.newName = EditorGUILayout.TextField("アップロード時の名前", e.newName);
                    if (comp != null && GUILayout.Button("コンポーネントを削除"))
                        removeComp = i;
                }
            }
            EditorGUILayout.EndScrollView();

            if (removeComp >= 0)
            {
                var c = GetOverrideComponent(entries[removeComp].target);
                if (c != null) Undo.DestroyObjectImmediate(c);
                entries.RemoveAt(removeComp);
            }
            else if (remove >= 0) entries.RemoveAt(remove);

            using (new EditorGUI.DisabledScope(!entries.Any(e => e.target != null && !string.IsNullOrEmpty(e.newName))))
            {
                if (GUILayout.Button("適用", GUILayout.Height(30)))
                    Apply();
            }
        }

        void AddSelection()
        {
            foreach (var go in Selection.gameObjects)
            {
                if (EditorUtility.IsPersistent(go)) continue;
                if (entries.Any(e => e.target == go)) continue;
                entries.Add(new Entry { target = go, newName = go.name });
            }
        }

        void LoadFromScene()
        {
            entries.Clear();
            for (int i = 0; i < SceneManager.sceneCount; i++)
            {
                var scene = SceneManager.GetSceneAt(i);
                if (!scene.isLoaded) continue;
                foreach (var root in scene.GetRootGameObjects())
                    foreach (var mb in root.GetComponentsInChildren<MonoBehaviour>(true))
                    {
                        if (mb == null || !IsOverrideType(mb.GetType())) continue;
                        var name = new SerializedObject(mb).FindProperty(NameField).stringValue;
                        entries.Add(new Entry { target = mb.gameObject, newName = name });
                    }
            }
        }

        // ---------------- 適用 ----------------

        struct Job
        {
            public GameObject go;
            public string className;
            public string name;
        }

        void Apply()
        {
            var jobs = new List<Job>();
            foreach (var e in entries)
            {
                if (e.target == null || string.IsNullOrEmpty(e.newName)) continue;
                var existing = GetOverrideComponent(e.target);
                jobs.Add(new Job
                {
                    go = e.target,
                    className = existing != null ? existing.GetType().Name : MakeClassName(e.target.name),
                    name = e.newName
                });
            }
            if (jobs.Count == 0) return;

            // 未作成の型は専用フォルダを作成(コンパイル後に適用を再開)
            var missing = jobs.Select(j => j.className).Distinct().Where(c => FindType(c) == null).ToList();
            if (missing.Count == 0)
            {
                ApplyJobs(jobs);
                return;
            }

            string parent = PickParentFolder();
            if (parent == null) return;
            foreach (var c in missing) InstallComponent(parent, c);

            var sb = new StringBuilder();
            foreach (var j in jobs)
                sb.AppendLine(GlobalObjectId.GetGlobalObjectIdSlow(j.go) + "\t" + j.className + "\t" + j.name.Replace("\t", " "));
            SessionState.SetString(PendingKey, sb.ToString());
            AssetDatabase.Refresh();
        }

        static void ApplyJobs(IEnumerable<Job> jobs)
        {
            int count = 0;
            foreach (var j in jobs)
            {
                if (j.go == null) continue;
                var type = FindType(j.className);
                if (type == null) continue;
                var comp = j.go.GetComponent(type);
                if (comp == null) comp = Undo.AddComponent(j.go, type);
                var so = new SerializedObject(comp);
                so.FindProperty(NameField).stringValue = j.name;
                so.ApplyModifiedProperties();
                EditorUtility.SetDirty(comp);
                count++;
            }
            Debug.Log($"[Name Override] {count} 個のオブジェクトに適用しました。");
        }

        [InitializeOnLoadMethod]
        static void ResumePending()
        {
            EditorApplication.delayCall += () =>
            {
                string data = SessionState.GetString(PendingKey, "");
                if (string.IsNullOrEmpty(data)) return;

                var jobs = new List<Job>();
                foreach (var line in data.Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    var parts = line.TrimEnd('\r').Split('\t');
                    if (parts.Length < 3) continue;
                    if (!GlobalObjectId.TryParse(parts[0], out var id)) continue;
                    var go = GlobalObjectId.GlobalObjectIdentifierToObjectSlow(id) as GameObject;
                    if (go != null) jobs.Add(new Job { go = go, className = parts[1], name = parts[2] });
                }
                if (jobs.Any(j => FindType(j.className) == null)) return; // まだコンパイル中

                SessionState.EraseString(PendingKey);
                ApplyJobs(jobs);
                foreach (var w in Resources.FindObjectsOfTypeAll<NameOverrideWindow>())
                {
                    w.LoadFromScene();
                    w.Repaint();
                }
            };
        }
    }
}
