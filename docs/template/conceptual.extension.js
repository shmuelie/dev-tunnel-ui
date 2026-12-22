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
  model._effectiveDescription = (model.description || model._defaultDescription || '').trim();

  var baseUrl = (model._siteBaseUrl || '').replace(/\/+$/, '');
  var pagePath = (model._path || '').replace(/\\/g, '/').replace(/^\/+/, '');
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
