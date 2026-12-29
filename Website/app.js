const field = document.getElementById('listingUrl');
const copyButton = document.getElementById('copyUrl');
const statusText = copyButton.querySelector('[role="status"]');
const label = statusText.textContent;
let timer;

document.getElementById('addListing').href =
  `vcc://vpm/addRepo?url=${encodeURIComponent(field.value)}`;

field.addEventListener('focus', () => field.select());
copyButton.addEventListener('click', async () => {
  try {
    await navigator.clipboard.writeText(field.value);
    statusText.textContent = 'URLをコピーしました';
  } catch {
    document.getElementById('manual').open = true;
    field.focus();
    field.select();
    statusText.textContent = '選択したURLをコピーしてください';
  }
  clearTimeout(timer);
  timer = setTimeout(() => { statusText.textContent = label; }, 2500);
});
