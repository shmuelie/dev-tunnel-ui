import assert from 'node:assert/strict';
import { mkdtempSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import test from 'node:test';
import {
  evaluateStoreSubmissionGate,
  mergeSubmissionPayload,
  pollCommitStatus,
  readZipEntries,
  redactSensitiveText,
  submitToMicrosoftStore,
  uploadZipToBlobSas,
  writeZipFile,
} from './Submit-MicrosoftStore.mjs';

function createFixtureFiles() {
  const dir = mkdtempSync(join(tmpdir(), 'dtui-store-test-'));
  const listingJsonPath = join(dir, 'listing.json');
  writeFileSync(listingJsonPath, JSON.stringify({
    product: { storeProductId: '9NHFN4LMWL5M' },
  }));
  const msixuploadPath = join(dir, 'DevTunnelUi_1.1.0.msixupload');
  writeFileSync(msixuploadPath, Buffer.from('fake-msixupload-bytes'));
  return { dir, listingJsonPath, msixuploadPath };
}

test('Release-intent gate isolates prereleases, PRs, historical tags, and manual backfills', () => {
  assert.deepEqual(
    evaluateStoreSubmissionGate({
      buildReason: 'push',
      sourceBranch: 'refs/tags/v1.1.0',
      isPrerelease: false,
      isLatestStable: true,
      submitToStore: false,
    }),
    { shouldSubmit: true, reason: 'latest-stable-tag-push' },
  );

  assert.deepEqual(
    evaluateStoreSubmissionGate({
      buildReason: 'IndividualCI',
      sourceBranch: 'refs/tags/v1.1.0-rc1',
      isPrerelease: true,
      isLatestStable: true,
      submitToStore: true,
    }),
    { shouldSubmit: false, reason: 'prerelease-tag' },
  );

  assert.deepEqual(
    evaluateStoreSubmissionGate({
      buildReason: 'push',
      sourceBranch: 'refs/tags/v1.0.0',
      isPrerelease: false,
      isLatestStable: false,
      submitToStore: false,
    }),
    { shouldSubmit: false, reason: 'historical-stable-tag' },
  );

  assert.deepEqual(
    evaluateStoreSubmissionGate({
      buildReason: 'workflow_dispatch',
      sourceBranch: 'refs/tags/v1.1.0',
      isPrerelease: false,
      isLatestStable: true,
      submitToStore: false,
    }),
    { shouldSubmit: false, reason: 'manual-run-opt-in-required' },
  );

  assert.deepEqual(
    evaluateStoreSubmissionGate({
      buildReason: 'workflow_dispatch',
      sourceBranch: 'refs/tags/v1.1.0',
      isPrerelease: false,
      isLatestStable: false,
      submitToStore: true,
    }),
    { shouldSubmit: true, reason: 'manual-explicit-submit' },
  );

  assert.deepEqual(
    evaluateStoreSubmissionGate({
      buildReason: 'pull_request',
      sourceBranch: 'refs/tags/v1.1.0',
      isPrerelease: false,
      isLatestStable: true,
      submitToStore: true,
    }),
    { shouldSubmit: false, reason: 'pull-request' },
  );
});

test('mergeSubmissionPayload preserves pricing, reconciles en-us/en-US, and merges image & trailer deltas', () => {
  const cloned = {
    id: 'sub-1',
    pricing: { trialPeriod: 'NoFreeTrial', priceId: 'Free', isAdvancedPricingModel: true },
    targetPublishMode: 'Immediate',
    applicationPackages: [
      { id: 'pkg-old', fileName: 'DevTunnelUi_1.0.0.msixupload', version: '1.0.0.0', fileStatus: 'Uploaded' },
    ],
    listings: {
      'en-us': {
        baseListing: {
          title: 'DevTunnel UI',
          description: 'Old description',
          releaseNotes: 'Old notes',
          images: [
            { id: 'img-1', fileName: 'screenshots/01-tunnels.png', imageType: 'Screenshot', description: 'Shot 1', fileStatus: 'Uploaded' },
            { id: 'img-2', fileName: 'screenshots/02-active-sessions.png', imageType: 'Screenshot', description: 'Shot 2', fileStatus: 'Uploaded' },
            { id: 'img-3', fileName: 'screenshots/03-old.png', imageType: 'Screenshot', description: 'Shot 3', fileStatus: 'Uploaded' },
          ],
        },
      },
    },
    trailers: [
      {
        id: 'tr-1',
        videoFileName: 'trailers/01-devtunnel-ui-overview.mp4',
        trailerAssets: {
          'en-us': {
            title: 'Overview',
            imageList: [{ id: 'timg-1', fileName: 'trailers/01-devtunnel-ui-overview-thumbnail.png', fileStatus: 'Uploaded' }],
          },
        },
      },
    ],
  };

  const delta = {
    notesForCertification: 'Updated certification notes',
    listings: {
      'en-US': {
        baseListing: {
          releaseNotes: 'DevTunnel UI 1.1.0 notes',
          images: [
            { fileName: 'screenshots/01-tunnels.png', imageType: 'Screenshot', description: 'Shot 1 new binary', fileStatus: 'PendingUpload' },
            { fileName: 'screenshots/02-active-sessions.png', imageType: 'Screenshot', description: 'Shot 2 caption only', fileStatus: 'Uploaded' },
            { fileName: 'screenshots/03-old.png', imageType: 'Screenshot', fileStatus: 'PendingDelete' },
          ],
        },
      },
    },
    trailers: [
      {
        videoFileName: 'trailers/01-devtunnel-ui-overview.mp4',
        videoStatus: 'Uploaded',
        trailerAssets: {
          'en-US': {
            title: 'Overview',
            imageList: [{ fileName: 'trailers/01-devtunnel-ui-overview-thumbnail.png', fileStatus: 'Uploaded', description: 'Thumb' }],
          },
        },
        closedCaptions: {
          'en-US': { fileName: 'trailers/01-devtunnel-ui-overview.en-US.vtt', fileStatus: 'PendingUpload' },
        },
      },
    ],
  };

  const { payload, requiredListingFiles } = mergeSubmissionPayload({
    clonedSubmission: cloned,
    msixuploadFileName: 'DevTunnelUi_1.1.0.msixupload',
    deltaSubmissionApi: delta,
  });

  assert.deepEqual(payload.pricing, cloned.pricing);
  assert.equal(payload.targetPublishMode, 'Manual');
  assert.equal(payload.notesForCertification, 'Updated certification notes');

  assert.equal(payload.applicationPackages[0].fileStatus, 'PendingDelete');
  assert.deepEqual(payload.applicationPackages[1], {
    fileName: 'DevTunnelUi_1.1.0.msixupload',
    fileStatus: 'PendingUpload',
  });

  assert.deepEqual(Object.keys(payload.listings), ['en-us']);
  const base = payload.listings['en-us'].baseListing;
  assert.equal(base.releaseNotes, 'DevTunnel UI 1.1.0 notes');
  assert.equal(base.description, 'Old description');

  const oldImg1 = base.images.find(i => i.id === 'img-1');
  const newImg1 = base.images.find(i => !i.id && i.fileName === 'screenshots/01-tunnels.png');
  const img2 = base.images.find(i => i.id === 'img-2');
  const img3 = base.images.find(i => i.id === 'img-3');
  assert.equal(oldImg1.fileStatus, 'PendingDelete');
  assert.equal(newImg1.fileStatus, 'PendingUpload');
  assert.equal(img2.fileStatus, 'Uploaded');
  assert.equal(img2.description, 'Shot 2 caption only');
  assert.equal(img3.fileStatus, 'PendingDelete');

  assert.deepEqual(requiredListingFiles, [
    'screenshots/01-tunnels.png',
    'trailers/01-devtunnel-ui-overview.en-US.vtt',
  ]);
});

test('End-to-end submission workflow uploads ZIP, updates, commits, and polls to PreProcessing', async () => {
  const { dir, listingJsonPath, msixuploadPath } = createFixtureFiles();
  try {
    const storeListingZipPath = join(dir, 'DevTunnelUi_1.1.0.0_store-listing.zip');
    writeZipFile(storeListingZipPath, [
      {
        name: 'submission-api.json',
        data: Buffer.from(JSON.stringify({
          listings: { 'en-US': { baseListing: { releaseNotes: 'Release 1.1.0' } } },
        })),
      },
    ]);

    let uploadedZipEntries = null;
    let statusPollCount = 0;

    const mockFetch = async (url, options = {}) => {
      if (url.includes('/oauth2/token')) {
        return new Response(JSON.stringify({ access_token: 'tok-secret-123', expires_in: 3600 }), { status: 200 });
      }
      if (url.endsWith('/applications/9NHFN4LMWL5M') && (options.method ?? 'GET') === 'GET') {
        return new Response(JSON.stringify({
          id: '9NHFN4LMWL5M',
          lastPublishedApplicationSubmission: { id: 'sub-prev' },
          pendingApplicationSubmission: null,
        }), { status: 200 });
      }
      if (url.endsWith('/submissions/sub-prev') && (options.method ?? 'GET') === 'GET') {
        return new Response(JSON.stringify({
          id: 'sub-prev',
          applicationPackages: [{ version: '1.0.0.0', fileStatus: 'Uploaded' }],
        }), { status: 200 });
      }
      if (url.endsWith('/applications/9NHFN4LMWL5M/submissions') && options.method === 'POST') {
        return new Response(JSON.stringify({
          id: 'sub-new',
          fileUploadUrl: 'https://blob.example/upload/sub-new?sv=2024&sig=TOPSECRET_SIG',
          pricing: { priceId: 'Free' },
          applicationPackages: [{ id: 'p1', version: '1.0.0.0', fileStatus: 'Uploaded' }],
          listings: { 'en-us': { baseListing: { releaseNotes: 'Old' } } },
        }), { status: 201 });
      }
      if (url.startsWith('https://blob.example/upload/sub-new') && options.method === 'PUT') {
        const tmpZip = join(dir, 'captured-upload.zip');
        writeFileSync(tmpZip, Buffer.from(options.body));
        uploadedZipEntries = [...readZipEntries(tmpZip).keys()];
        return new Response('', { status: 201 });
      }
      if (url.endsWith('/submissions/sub-new') && options.method === 'PUT') {
        const body = JSON.parse(options.body);
        assert.equal(body.targetPublishMode, 'Manual');
        assert.equal(body.listings['en-us'].baseListing.releaseNotes, 'Release 1.1.0');
        assert.deepEqual(body.pricing, { priceId: 'Free' });
        return new Response(JSON.stringify(body), { status: 200 });
      }
      if (url.endsWith('/submissions/sub-new/commit') && options.method === 'POST') {
        return new Response('', { status: 202 });
      }
      if (url.endsWith('/submissions/sub-new/status') && (options.method ?? 'GET') === 'GET') {
        statusPollCount++;
        const status = statusPollCount === 1 ? 'CommitStarted' : 'PreProcessing';
        return new Response(JSON.stringify({ status, statusDetails: { errors: [], warnings: [] } }), { status: 200 });
      }
      throw new Error(`Unexpected mock request: ${options.method ?? 'GET'} ${url}`);
    };

    const logs = [];
    const result = await submitToMicrosoftStore({
      listingJsonPath,
      msixuploadPath,
      storeListingZipPath,
      packageVersion: '1.1.0.0',
      tenantId: 'contoso-tenant',
      clientId: 'app-client',
      clientSecret: 'super-secret-value',
      fetchImpl: mockFetch,
      pollIntervalMs: 1,
      sleepImpl: async () => {},
      log: m => logs.push(m),
    });

    assert.equal(result.mode, 'submitted');
    assert.equal(result.submissionId, 'sub-new');
    assert.equal(result.status, 'PreProcessing');
    assert.deepEqual(uploadedZipEntries, ['DevTunnelUi_1.1.0.msixupload']);
    assert.equal(statusPollCount, 2);
    for (const line of logs) {
      assert.ok(!line.includes('super-secret-value'));
      assert.ok(!line.includes('tok-secret-123'));
      assert.ok(!line.includes('TOPSECRET_SIG'));
    }
  } finally {
    rmSync(dir, { recursive: true, force: true });
  }
});

test('Pending submission handling: idempotent on same version, fail fast on different, opt-in draft replace only', async () => {
  const { dir, listingJsonPath, msixuploadPath } = createFixtureFiles();
  try {
    const storeListingZipPath = join(dir, 'DevTunnelUi_1.1.0.0_store-listing.zip');
    writeZipFile(storeListingZipPath, [{ name: 'listing-state.json', data: Buffer.from('{}') }]);

    function makeMock(pendingStatus, pendingVersion, onDelete = () => {}) {
      return async (url, options = {}) => {
        if (url.includes('/oauth2/token')) {
          return new Response(JSON.stringify({ access_token: 'tok', expires_in: 3600 }), { status: 200 });
        }
        if (url.endsWith('/applications/9NHFN4LMWL5M')) {
          return new Response(JSON.stringify({
            id: '9NHFN4LMWL5M',
            pendingApplicationSubmission: { id: 'sub-pend' },
          }), { status: 200 });
        }
        if (url.endsWith('/submissions/sub-pend') && (options.method ?? 'GET') === 'GET') {
          return new Response(JSON.stringify({
            id: 'sub-pend',
            status: pendingStatus,
            applicationPackages: [{ version: pendingVersion, fileStatus: 'Uploaded' }],
          }), { status: 200 });
        }
        if (url.endsWith('/submissions/sub-pend/status')) {
          return new Response(JSON.stringify({ status: pendingStatus, statusDetails: { errors: [], warnings: [] } }), { status: 200 });
        }
        if (url.endsWith('/submissions/sub-pend') && options.method === 'DELETE') {
          onDelete();
          return new Response(null, { status: 204 });
        }
        if (url.endsWith('/submissions') && options.method === 'POST') {
          return new Response(JSON.stringify({
            id: 'sub-fresh',
            fileUploadUrl: 'https://blob.example/upload/sub-fresh?sig=SECRET',
            applicationPackages: [],
            listings: { 'en-us': { baseListing: {} } },
          }), { status: 201 });
        }
        if (url.startsWith('https://blob.example/')) return new Response('', { status: 201 });
        if (url.endsWith('/submissions/sub-fresh') && options.method === 'PUT') return new Response('{}', { status: 200 });
        if (url.endsWith('/submissions/sub-fresh/commit') && options.method === 'POST') return new Response('', { status: 202 });
        if (url.endsWith('/submissions/sub-fresh/status')) return new Response(JSON.stringify({ status: 'PreProcessing' }), { status: 200 });
        throw new Error(`Unexpected ${options.method ?? 'GET'} ${url}`);
      };
    }

    const baseOpts = {
      listingJsonPath,
      msixuploadPath,
      storeListingZipPath,
      packageVersion: '1.1.0.0',
      tenantId: 't',
      clientId: 'c',
      clientSecret: 's',
      pollIntervalMs: 1,
      sleepImpl: async () => {},
      log: () => {},
    };

    const sameRes = await submitToMicrosoftStore({
      ...baseOpts,
      fetchImpl: makeMock('Certification', '1.1.0.0'),
    });
    assert.equal(sameRes.mode, 'already-submitted');
    assert.equal(sameRes.submissionId, 'sub-pend');

    await assert.rejects(
      submitToMicrosoftStore({
        ...baseOpts,
        replacePendingStoreDraft: true,
        fetchImpl: makeMock('PendingPublication', '1.0.0.0'),
      }),
      /never auto-deleted/,
    );

    await assert.rejects(
      submitToMicrosoftStore({
        ...baseOpts,
        replacePendingStoreDraft: false,
        fetchImpl: makeMock('PendingCommit', '1.0.0.0'),
      }),
      /replacePendingStoreDraft=true/,
    );

    let deleted = false;
    const replaced = await submitToMicrosoftStore({
      ...baseOpts,
      replacePendingStoreDraft: true,
      fetchImpl: makeMock('CommitFailed', '1.0.0.0', () => { deleted = true; }),
    });
    assert.equal(deleted, true);
    assert.equal(replaced.mode, 'submitted');
    assert.equal(replaced.submissionId, 'sub-fresh');
  } finally {
    rmSync(dir, { recursive: true, force: true });
  }
});

test('pollCommitStatus surfaces CommitFailed details and timeout errors, and redaction strips secrets/SAS', async () => {
  await assert.rejects(
    pollCommitStatus({
      submissionId: 'sub-fail',
      fetchStatus: async () => ({
        status: 'CommitFailed',
        statusDetails: { errors: [{ code: 'InvalidPackage', details: 'Bad manifest' }], warnings: [] },
      }),
      intervalMs: 1,
      timeoutMs: 100,
      sleepImpl: async () => {},
    }),
    /CommitFailed.*InvalidPackage: Bad manifest/,
  );

  let clock = 0;
  await assert.rejects(
    pollCommitStatus({
      submissionId: 'sub-slow',
      fetchStatus: async () => ({ status: 'CommitStarted' }),
      intervalMs: 10,
      timeoutMs: 15,
      nowMs: () => clock,
      sleepImpl: async ms => { clock += ms; },
    }),
    /Timed out waiting/,
  );

  const redacted = redactSensitiveText(
    'Failed PUT https://blob.core.windows.net/c/b?sv=2024&sig=abc123XYZ&se=2099 with Bearer eyJtok and mySecret!',
    ['mySecret!'],
  );
  assert.ok(!redacted.includes('abc123XYZ'));
  assert.ok(!redacted.includes('eyJtok'));
  assert.ok(!redacted.includes('mySecret!'));
  assert.ok(redacted.includes('sig=[REDACTED]'));
});

test('uploadZipToBlobSas switches to chunked Put Block + Put Block List above singlePutMaxBytes', async () => {
  const dir = mkdtempSync(join(tmpdir(), 'dtui-blob-test-'));
  try {
    const zipPath = join(dir, 'big.zip');
    writeFileSync(zipPath, Buffer.alloc(1024, 0x41));
    const requests = [];
    const info = await uploadZipToBlobSas({
      sasUrl: 'https://blob.example/container/blob?sv=2024&sig=SECRET',
      zipPath,
      singlePutMaxBytes: 256,
      blockSizeBytes: 400,
      fetchImpl: async (url, options) => {
        requests.push({ method: options.method, url });
        return new Response('', { status: 201 });
      },
    });
    assert.equal(info.mode, 'block-list');
    assert.equal(info.blocks, 3);
    assert.equal(requests.length, 4);
    assert.ok(requests[0].url.includes('comp=block&blockid='));
    assert.ok(requests[3].url.includes('comp=blocklist'));
  } finally {
    rmSync(dir, { recursive: true, force: true });
  }
});

test('Dry-run validates bundle without contacting network, and published version regression fails fast', async () => {
  const { dir, listingJsonPath, msixuploadPath } = createFixtureFiles();
  try {
    const storeListingZipPath = join(dir, 'DevTunnelUi_1.1.0.0_store-listing.zip');
    writeZipFile(storeListingZipPath, [
      {
        name: 'submission-api.json',
        data: Buffer.from(JSON.stringify({
          listings: { 'en-US': { baseListing: { releaseNotes: 'Dry run notes' } } },
        })),
      },
    ]);

    const dry = await submitToMicrosoftStore({
      listingJsonPath,
      msixuploadPath,
      storeListingZipPath,
      packageVersion: '1.1.0.0',
      dryRun: true,
      fetchImpl: async () => { throw new Error('Network must not be called during dry-run.'); },
    });
    assert.equal(dry.mode, 'dry-run');
    assert.equal(dry.appId, '9NHFN4LMWL5M');
    assert.deepEqual(dry.uploadFiles, ['DevTunnelUi_1.1.0.msixupload']);

    await assert.rejects(
      submitToMicrosoftStore({
        listingJsonPath,
        msixuploadPath,
        storeListingZipPath,
        packageVersion: '1.0.0.0',
        tenantId: 't',
        clientId: 'c',
        clientSecret: 's',
        fetchImpl: async url => {
          if (url.includes('/oauth2/token')) return new Response(JSON.stringify({ access_token: 'tok', expires_in: 3600 }), { status: 200 });
          if (url.endsWith('/applications/9NHFN4LMWL5M')) {
            return new Response(JSON.stringify({ lastPublishedApplicationSubmission: { id: 'sub-pub' } }), { status: 200 });
          }
          if (url.endsWith('/submissions/sub-pub')) {
            return new Response(JSON.stringify({ applicationPackages: [{ version: '1.0.0.0', fileStatus: 'Uploaded' }] }), { status: 200 });
          }
          throw new Error(`Unexpected ${url}`);
        },
        log: () => {},
      }),
      /not newer than already-published/,
    );
  } finally {
    rmSync(dir, { recursive: true, force: true });
  }
});
