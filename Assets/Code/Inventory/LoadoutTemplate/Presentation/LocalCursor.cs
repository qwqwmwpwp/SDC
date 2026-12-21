using UnityEngine;

namespace SDC.Presentation
{
    // 协调本机界面指针与观察镜头对同一鼠标的占用。
    public static class LocalCursor
    {
        private static int pointers, views;
        private static CursorLockMode originalLock;
        private static bool originalVisible;

        // 开始新一局时清除上次运行的占用计数。
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Reset() => pointers = views = 0;

        // 界面持有指针时允许自由移动和点击。
        public static void SetPointerActive(bool active) => Change(ref pointers, active);

        // 自己持有的指针允许用快捷键关窗，其他界面占用时不响应底层窗口快捷键。
        internal static bool HasOtherPointer(bool ownsPointer) => pointers > (ownsPointer ? 1 : 0);

        // 观察镜头持有鼠标时，在所有窗口关闭后恢复锁定。
        public static void SetViewActive(bool active) => Change(ref views, active);

        // 最先进入时保存系统状态，最后退出时恢复，中途始终优先显示窗口指针。
        private static void Change(ref int owners, bool active)
        {
            if (active && pointers + views == 0)
            {
                originalLock = Cursor.lockState;
                originalVisible = Cursor.visible;
            }
            owners += active ? 1 : -1;
            if (pointers > 0)
            {
                Cursor.lockState = CursorLockMode.None;
                Cursor.visible = true;
            }
            else if (views > 0)
            {
                Cursor.lockState = CursorLockMode.Locked;
                Cursor.visible = false;
            }
            else
            {
                Cursor.lockState = originalLock;
                Cursor.visible = originalVisible;
            }
        }
    }
}
