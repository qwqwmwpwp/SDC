using System;
using TMPro;
using UnityEngine;

// 连接、载入、暂停和确认各有独立排版，共用文字和操作绑定。
internal sealed class LobbyDialog : MonoBehaviour
{
    [SerializeField] private TMP_Text heading, message;
    [SerializeField] private LobbyButton accept, cancel;

    internal void Show(string text, Action yes, Action no, string title = null, string cancelText = null,
        string acceptText = null)
    {
        if (title != null) heading.text = title;
        if (text != null) message.text = text;
        if (accept)
        {
            accept.Click = yes;
            if (acceptText != null) accept.SetText(acceptText);
        }
        cancel.Click = no;
        cancel.gameObject.SetActive(no != null);
        if (cancelText != null) cancel.SetText(cancelText);
    }

    private void OnDisable()
    {
        if (accept) accept.Click = null;
        cancel.Click = null;
    }
}
