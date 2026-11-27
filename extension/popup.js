const status = document.getElementById('status');
function show(text, error = false) { status.textContent = text; status.classList.toggle('error', error); }
for (const action of ['start', 'settings', 'reconnect']) {
  document.getElementById(action).addEventListener('click', async event => {
    const button = event.currentTarget;
    button.disabled = true;
    show(action === 'start' ? '正在读取当前章节并连接桌面…' : '正在连接桌面…');
    try {
      const result = await chrome.runtime.sendMessage({ action });
      if (!result.ok) throw new Error(result.error || result.message || '操作未完成。');
      show(action === 'start' ? `${result.title}，已发送 ${result.characters} 字。` : '桌面连接正常。');
    } catch (error) { show(error.message, true); }
    finally { button.disabled = false; }
  });
}
chrome.runtime.sendMessage({ action: 'status' }).then(value => {
  if (value.error) show(value.error, true);
  else if (value.connected) show(value.title ? `已连接 · ${value.title}` : '桌面连接正常，可以开始阅读。');
}).catch(error => show(error.message, true));
