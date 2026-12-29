// Noodle Shader VCC listing page
const LISTING_URL = "{{ listingInfo.Url }}";

(() => {
  const addUrl = `vcc://vpm/addRepo?url=${encodeURIComponent(LISTING_URL)}`;
  document.querySelectorAll('a[href^="vcc://"]').forEach(a => { a.href = addUrl; });

  const toast = document.getElementById('toast');
  let timer;
  const show = (msg) => {
    toast.textContent = msg;
    toast.classList.add('show');
    clearTimeout(timer);
    timer = setTimeout(() => toast.classList.remove('show'), 1800);
  };

  const field = document.getElementById('listingUrl');
  document.getElementById('copyUrl').addEventListener('click', async () => {
    try {
      await navigator.clipboard.writeText(LISTING_URL);
    } catch {
      field.select();
      document.execCommand('copy');
    }
    show('URLをコピー');
  });
  field.addEventListener('focus', () => field.select());
})();
