(async () => {
  const target = document.getElementById('download-count');
  if (!target) return;
  try {
    let total = 0;
    for (let page = 1; ; page++) {
      const response = await fetch('https://api.github.com/repos/antonbwxp-blip/Singlight/releases?per_page=100&page=' + page, { headers: { Accept: 'application/vnd.github+json' }, credentials: 'omit' });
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
