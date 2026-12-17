(async () => {
  const target = document.getElementById('download-count');
  if (!target) return;
  try {
    let total = 0;
    for (let page = 1; ; page++) {
      const response = await fetch('https://api.github.com/repos/antonbwxp-blip/Singlight/releases?per_page=100&page=' + page, { headers: { Accept: 'application/vnd.github+json' }, credentials: 'omit', referrerPolicy: 'no-referrer', signal: AbortSignal.timeout(12000) });
      if (!response.ok) throw new Error('GitHub API ' + response.status);
      const releases = await response.json();
      if (!Array.isArray(releases)) throw new Error('Unexpected release data');
      for (const release of releases) {
        for (const asset of release.assets || []) {
          if (/^Singlight-Studio-[\d.]+-Windows-x64\.zip$/i.test(asset.name) && Number.isSafeInteger(asset.download_count)) total += asset.download_count;
        }
      }
      if (releases.length < 100) break;
      if (page >= 20) throw new Error('Too many releases');
    }
    target.textContent = new Intl.NumberFormat('en').format(total);
  } catch {
    target.textContent = 'Count temporarily unavailable';
  }
})();

(async () => {
  const target = document.getElementById('view-count');
  if (!target) return;
  const readOnly = target.hasAttribute('data-readonly');
  try {
    const action = readOnly ? 'get' : 'hit';
    const response = await fetch('https://abacus.jasoncameron.dev/' + action + '/antonbwxp-blip.github.io/singlightviews', {
      cache: 'no-store', credentials: 'omit', referrerPolicy: 'no-referrer',
      signal: AbortSignal.timeout(12000)
    });
    if (!response.ok) throw new Error('Counter unavailable');
    const {value} = await response.json();
    if (!Number.isSafeInteger(value) || value < 0) throw new Error('Invalid count');
    target.textContent = new Intl.NumberFormat('en').format(value);
  } catch {
    target.textContent = 'Count temporarily unavailable';
  }
})();