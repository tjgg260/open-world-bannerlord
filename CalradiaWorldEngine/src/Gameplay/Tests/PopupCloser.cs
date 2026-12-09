using System;
using System.Reflection;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade.ViewModelCollection.Inquiries;

namespace CalradiaWorldEngine.Gameplay.Tests
{
    /// <summary>
    /// Tests only: campaign inquiries and story pop-ups (War Sails' "Call of the Oceans" after character creation, "Troubled
    /// Waters", ...) would stay over the world, covering screenshots and the camera. Every test mode (AutoTest.Enabled)
    /// answers them as a click would, through the native query manager's active pop-up (GauntletQueryManager
    /// ._activeDataSource): the cancel button when there is one (it declines offers such as "Take me to Ostican now"),
    /// else the one button. Scene notifications are hidden. Each is logged with its title and the option taken. Free
    /// play keeps the native behaviour: the player reads it and clicks.
    /// </summary>
    public static class PopupCloser
    {
        /// <summary>Set by a test step that shows an inquiry on purpose and answers it itself.</summary>
        public static bool Suspended;

        public static int Closed { get; private set; }
        public static string LastClosed { get; private set; }

        private static FieldInfo _activeDataSource;
        private static bool _looked;

        /// <summary>A type by full name among the loaded assemblies (module assemblies are loaded from their files, which
        /// Type.GetType's assembly-qualified lookup does not see).</summary>
        public static Type FindType(string fullName)
        {
            foreach (Assembly a in AppDomain.CurrentDomain.GetAssemblies())
            {
                Type t = a.GetType(fullName, false);
                if (t != null) return t;
            }
            return null;
        }

        private static FieldInfo ActiveDataSource
        {
            get
            {
                if (!_looked)
                {
                    _looked = true;
                    _activeDataSource = FindType("TaleWorlds.MountAndBlade.GauntletUI.GauntletQueryManager")?.GetField("_activeDataSource", BindingFlags.Static | BindingFlags.NonPublic);
                    Log.Info($"test: pop-up closer {(_activeDataSource != null ? "found" : "did NOT find")} the native query manager's active pop-up");
                }
                return _activeDataSource;
            }
        }

        /// <summary>A pop-up is answered once it has been up this long (a test step that expects it answers it first).</summary>
        public const float AnswerAfter = 2f;
        private static PopUpBaseVM _seen;
        private static float _seenFor;

        /// <summary>The native pop-up on screen now (null: none, or the query manager is not the Gauntlet one).</summary>
        public static PopUpBaseVM Active => ActiveDataSource?.GetValue(null) as PopUpBaseVM;

        /// <summary>GameplayHost.OnApplicationTick, in test runs.</summary>
        internal static void Tick(float dt)
        {
            if (Suspended || !AutoTest.Enabled) return;
            if (!InformationManager.IsAnyInquiryActive() && MBInformationManager.GetIsAnySceneNotificationActive() != true)
            {
                _seen = null;
                _seenFor = 0f;
                return;
            }
            PopUpBaseVM vm = Active;
            if (vm != _seen) { _seen = vm; _seenFor = 0f; }
            if ((_seenFor += dt) < AnswerAfter) return;
            _seenFor = 0f;
            CloseOne();
        }

        /// <summary>Answers the pop-up on screen, if any; returns what it did (for the test's own record), else null.</summary>
        public static string CloseOne()
        {
            try
            {
                if (InformationManager.IsAnyInquiryActive())
                {
                    PopUpBaseVM vm = Active;
                    string what;
                    if (vm == null)
                    {
                        InformationManager.HideInquiry();
                        what = "an inquiry (unknown query manager) hidden";
                    }
                    else
                    {
                        bool cancel = vm.IsButtonCancelShown && vm.IsButtonCancelEnabled;
                        string title = vm.TitleText;
                        string option = cancel ? vm.ButtonCancelLabel : vm.ButtonOkLabel;
                        if (cancel) vm.ExecuteNegativeAction();
                        else vm.ExecuteAffirmativeAction();
                        if (InformationManager.IsAnyInquiryActive() && Active == vm) InformationManager.HideInquiry();   // a button that did not close it
                        what = $"\"{title}\" -> \"{option}\"";
                    }
                    return Done("pop-up " + what);
                }
                if (MBInformationManager.GetIsAnySceneNotificationActive() == true)
                {
                    string title = MBInformationManager.GetActiveSceneNotificationData()?.TitleText?.ToString() ?? "?";
                    MBInformationManager.HideSceneNotification();
                    return Done($"scene notification \"{title}\" hidden");
                }
            }
            catch (Exception e)
            {
                Log.Info($"test: closing a campaign pop-up failed: {e.GetType().Name}: {e.Message}");
                try { InformationManager.HideInquiry(); } catch (Exception) { }
            }
            return null;
        }

        private static string Done(string what)
        {
            Closed++;
            LastClosed = what;
            Log.Info($"test: closed campaign {what}");
            return what;
        }
    }
}
