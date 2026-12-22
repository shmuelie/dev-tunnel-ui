const shareButton = document.getElementById('share-page-btn');
if (shareButton && typeof navigator.share === 'function') {
  shareButton.hidden = false;
  shareButton.addEventListener('click', async () => {
    try {
      await navigator.share({
        title: shareButton.dataset.shareTitle || document.title,
        text: shareButton.dataset.shareText || '',
        url: shareButton.dataset.shareUrl || window.location.href
      });
    } catch (error) {
      if (error && error.name === 'AbortError') {
        return;
      }
      throw error;
    }
  });
}
