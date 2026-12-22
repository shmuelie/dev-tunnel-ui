exports.preTransform = function (model) {
  return model;
};

exports.postTransform = function (model) {
  var appTitle = (model._appTitle || model._appName || '').trim();
  var rawTitle = (model.title || '').trim();

  model._pageTitle = (rawTitle && appTitle && rawTitle !== appTitle)
    ? rawTitle + ' | ' + appTitle
    : (rawTitle || appTitle);
  model._ogTitle = rawTitle || appTitle;
  var rootDescriptions = {
    'PRIVACY.html': 'Privacy Policy for DevTunnel UI — zero telemetry, local DPAPI token encryption, and direct connections to Microsoft and GitHub services.',
    'CHANGELOG.html': 'Release history and notable changes for DevTunnel UI, a native WinUI 3 desktop companion for Microsoft Dev Tunnels.',
    'SECURITY.html': 'Security Policy and vulnerability reporting for DevTunnel UI — full-trust MSIX boundaries, DPAPI token cache, and SSH hosting security.'
  };

  var rawPath = (model._path || '').replace(/\\/g, '/').replace(/^\/+/, '');
  var fallbackDesc = rootDescriptions[rawPath] || model._defaultDescription || '';
  model._effectiveDescription = (model.description || fallbackDesc).trim();

  if (typeof model.sourceurl === 'string') {
    model.sourceurl = model.sourceurl.replace(/\/#L1$/, '').replace(/\/#L(\d+)$/, '#L$1');
  }
  if (typeof model.docurl === 'string') {
    model.docurl = model.docurl.replace(/\/#L1$/, '').replace(/\/#L(\d+)$/, '#L$1');
  }

  var baseUrl = (model._siteBaseUrl || '').replace(/\/+$/, '');
  var pagePath = rawPath;
  if (pagePath === 'index.html') {
    pagePath = '';
  } else if (pagePath.endsWith('/index.html')) {
    pagePath = pagePath.slice(0, -'index.html'.length);
  }
  if (baseUrl) {
    model._canonicalUrl = baseUrl + '/' + pagePath;
  }

  var socialImagePath = (model._socialImagePath || '').replace(/^\/+/, '');
  if (baseUrl && socialImagePath) {
    model._socialImageUrl = baseUrl + '/' + socialImagePath;
  }

  return model;
};
