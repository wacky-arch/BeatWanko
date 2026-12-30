(() => {
  const STEAM_ID64_REGEX = /^7656119\d{10}$/;
  const REPLAY_MAX_ATTEMPTS = 4;

  const urlParams = new URLSearchParams(window.location.search);
  const configuredApi = (urlParams.get('api') || window.BEATWANKO_CONFIG?.API_BASE_URL || '').trim().replace(/\/+$/, '');
  const initialModeParam = (urlParams.get('mode') || '').trim();

  let allRankings = [];
  const rankingsBySlug = new Map();
  let currentMode = initialModeParam || 'unconditional';
  let showingArchive = false;
  let selectedArchiveYear = 'all';
  let activeRunForDownload = null;
  let activeRunModalSeq = 0;

  const els = {
    modVersionLabel: document.getElementById('mod-version-label'),
    modeTabs: document.getElementById('mode-tabs'),
    limitedZone: document.getElementById('limited-zone'),
    limitedCards: document.getElementById('limited-cards'),
    archiveView: document.getElementById('archive-view'),
    archiveLegacySection: document.getElementById('archive-legacy-section'),
    archiveLegacyGrid: document.getElementById('archive-legacy-grid'),
    archiveLimitedSection: document.getElementById('archive-limited-section'),
    archiveYearFilters: document.getElementById('archive-year-filters'),
    archiveLimitedGroups: document.getElementById('archive-limited-groups'),
    archiveEmpty: document.getElementById('archive-empty'),
    boardView: document.getElementById('board-view'),
    archiveBanner: document.getElementById('archive-banner'),
    archiveBannerText: document.getElementById('archive-banner-text'),
    body: document.getElementById('leaderboard-body'),
    ruleText: document.getElementById('mode-rule-text'),
    statPlayers: document.getElementById('stat-players'),
    statTopCups: document.getElementById('stat-top-cups'),
    statusBox: document.getElementById('status-box'),
    runModal: document.getElementById('run-modal'),
    runModalTitle: document.getElementById('run-modal-title'),
    runModalSub: document.getElementById('run-modal-sub'),
    runSummaryBar: document.getElementById('run-summary-bar'),
    runSongsBody: document.getElementById('run-songs-body'),
    btnDownloadBplist: document.getElementById('btn-download-bplist'),
    historyModal: document.getElementById('history-modal'),
    historyModalTitle: document.getElementById('history-modal-title'),
    historyModalSub: document.getElementById('history-modal-sub'),
    historyList: document.getElementById('history-list'),
  };

  function escapeHtml(value) {
    return String(value ?? '')
      .replace(/&/g, '&amp;')
      .replace(/</g, '&lt;')
      .replace(/>/g, '&gt;')
      .replace(/"/g, '&quot;')
      .replace(/'/g, '&#39;');
  }

  function formatDuration(sec) {
    const total = Math.max(0, Math.floor(Number(sec) || 0));
    const h = Math.floor(total / 3600);
    const m = Math.floor((total % 3600) / 60);
    const s = total % 60;
    if (h > 0) return `${h}時間${String(m).padStart(2, '0')}分${String(s).padStart(2, '0')}秒`;
    return `${m}分${String(s).padStart(2, '0')}秒`;
  }

  function formatDate(iso) {
    const d = new Date(iso);
    if (Number.isNaN(d.getTime())) return String(iso || '');
    return d.toLocaleString('ja-JP', {
      year: 'numeric',
      month: '2-digit',
      day: '2-digit',
      hour: '2-digit',
      minute: '2-digit',
    });
  }

  function formatPeriod(startsAt, endsAt) {
    if (!startsAt && !endsAt) return '';
    if (startsAt && endsAt) return `開催期間：${formatDate(startsAt)} 〜 ${formatDate(endsAt)}`;
    if (endsAt) return `受付終了：${formatDate(endsAt)}`;
    return `開始：${formatDate(startsAt)} 〜`;
  }

  function getArchiveYearMonth(r) {
    const iso = r.ends_at || r.starts_at || r.updated_at || r.created_at;
    const d = iso ? new Date(iso) : null;
    if (!d || Number.isNaN(d.getTime())) {
      return { year: 'その他', monthKey: 'その他', monthLabel: 'その他' };
    }
    const year = String(d.getFullYear());
    const month = String(d.getMonth() + 1).padStart(2, '0');
    return { year, monthKey: `${year}-${month}`, monthLabel: `${year}年${month}月` };
  }

  function getRankingTitle(slug, fallback) {
    const r = rankingsBySlug.get(slug);
    return r?.title || fallback || slug;
  }

  function formatEndReasonBadge(reason, mode, clearedCount) {
    const r = rankingsBySlug.get(mode);
    const stepCount =
      r?.rule_type === 'stepup' && Array.isArray(r?.rule_config?.steps) ? r.rule_config.steps.length : 0;
    const count = Number(clearedCount) || 0;
    if (reason === 'complete' || (stepCount > 0 && count >= stepCount)) {
      return `<span class="badge badge-complete">👑 ${count}曲完走</span>`;
    }
    if (reason === 'close_lid') {
      return '<span class="badge badge-lid">蓋閉じ記録</span>';
    }
    return '<span class="badge badge-fail">Fail終了</span>';
  }

  function sourceLabel(src) {
    if (src === 'scoresaber') return 'ScoreSaber';
    if (src === 'beatleader') return 'BeatLeader';
    return 'Steam/Platform';
  }

  function setStatus(message) {
    if (!message) {
      els.statusBox.classList.add('hidden');
      els.statusBox.textContent = '';
      return;
    }
    els.statusBox.textContent = message;
    els.statusBox.classList.remove('hidden');
  }

  function updateUrlMode(modeSlug) {
    try {
      const next = new URL(window.location.href);
      next.searchParams.set('mode', modeSlug);
      if (urlParams.get('api')) {
        next.searchParams.set('api', urlParams.get('api'));
      }
      window.history.replaceState(null, '', next.toString());
    } catch {
      // Ignore history API restrictions
    }
  }

  function getStepRangeHint(r) {
    if (r?.rule_type !== 'stepup' || !Array.isArray(r?.rule_config?.steps) || !r.rule_config.steps.length) {
      return '';
    }
    const steps = r.rule_config.steps;
    const first = steps[0]?.label || '';
    const last = steps[steps.length - 1]?.label || '';
    return first && last ? ` (${first}→${last})` : '';
  }

  function getPermanentActive() {
    return allRankings.filter((r) => r.category === 'permanent' && r.effective_status === 'active');
  }

  function getLimitedActive() {
    return allRankings.filter((r) => r.category === 'limited' && r.effective_status === 'active');
  }

  function getArchivedRankings() {
    return allRankings.filter((r) => r.is_archived && r.effective_status !== 'hidden');
  }

  function renderTabsAndZones() {
    const permanentActive = getPermanentActive();
    const limitedActive = getLimitedActive();
    const archivedAll = getArchivedRankings();

    // Zone 1: Permanent active tabs + Archive toggle button
    const tabHtml = permanentActive
      .map((r) => {
        const isActive = !showingArchive && r.slug === currentMode;
        const label = `${r.short_title || r.title}${getStepRangeHint(r)}`;
        return `
          <button class="tab-btn ${isActive ? 'active' : ''}" data-mode="${escapeHtml(r.slug)}" type="button">
            <span class="tab-icon">${escapeHtml(r.icon || '🏆')}</span>
            <span>${escapeHtml(label)}</span>
          </button>
        `;
      })
      .join('');

    const archiveBtnHtml = archivedAll.length > 0
      ? `
        <button class="tab-btn tab-btn-archive ${showingArchive ? 'active' : ''}" data-action="toggle-archive" type="button">
          <span class="tab-icon">📦</span>
          <span>アーカイブ (${archivedAll.length})</span>
        </button>
      `
      : '';

    els.modeTabs.innerHTML = tabHtml + archiveBtnHtml;

    // Zone 2: Limited active events
    if (limitedActive.length > 0) {
      els.limitedZone.classList.remove('hidden');
      els.limitedCards.innerHTML = limitedActive
        .map((r) => {
          const isActive = !showingArchive && r.slug === currentMode;
          const period = r.ends_at ? `終了：${formatDate(r.ends_at)}` : '開催中';
          const players = Number(r.player_count) || 0;
          return `
            <button class="limited-card ${isActive ? 'active' : ''}" data-mode="${escapeHtml(r.slug)}" type="button">
              <div class="limited-card-title">
                <span>${escapeHtml(r.icon || '🔥')}</span>
                <span>${escapeHtml(r.title)}</span>
              </div>
              <div class="limited-card-meta">${escapeHtml(period)} ／ ${players}人参加</div>
            </button>
          `;
        })
        .join('');
    } else {
      els.limitedZone.classList.add('hidden');
      els.limitedCards.innerHTML = '';
    }

    renderArchiveView(archivedAll);
  }

  function renderArchiveCard(r) {
    const players = Number(r.player_count) || 0;
    const top = r.top_entry
      ? `1位：${escapeHtml(r.top_entry.display_name)}（${Number(r.top_entry.cleared_count)}杯 / ${Number(r.top_entry.total_score).toLocaleString('ja-JP')}）`
      : '記録なし';
    const period = formatPeriod(r.starts_at, r.ends_at);
    const statusLabel = r.effective_status === 'grace' ? '集計確定中（受付締切）' : 'アーカイブ・閲覧専用';
    return `
      <button class="archive-card ${!showingArchive && r.slug === currentMode ? 'active' : ''}" data-mode="${escapeHtml(r.slug)}" type="button">
        <div class="archive-card-head">
          <span class="archive-card-title">${escapeHtml(r.icon || '📦')} ${escapeHtml(r.title)}</span>
          <span class="badge badge-archive">${escapeHtml(statusLabel)}</span>
        </div>
        ${period ? `<div class="archive-card-period">${escapeHtml(period)}</div>` : ''}
        <div class="archive-card-stats">参加者：${players}人 ／ ${top}</div>
      </button>
    `;
  }

  function renderArchiveView(archivedAll) {
    const legacyPermanent = archivedAll.filter((r) => r.category === 'permanent');
    const limitedArchived = archivedAll.filter((r) => r.category === 'limited');

    if (legacyPermanent.length === 0 && limitedArchived.length === 0) {
      els.archiveLegacySection.classList.add('hidden');
      els.archiveLimitedSection.classList.add('hidden');
      els.archiveEmpty.classList.remove('hidden');
      return;
    }
    els.archiveEmpty.classList.add('hidden');

    if (legacyPermanent.length > 0) {
      els.archiveLegacySection.classList.remove('hidden');
      els.archiveLegacyGrid.innerHTML = legacyPermanent.map(renderArchiveCard).join('');
    } else {
      els.archiveLegacySection.classList.add('hidden');
      els.archiveLegacyGrid.innerHTML = '';
    }

    if (limitedArchived.length > 0) {
      els.archiveLimitedSection.classList.remove('hidden');
      const years = Array.from(new Set(limitedArchived.map((r) => getArchiveYearMonth(r).year))).sort((a, b) =>
        b.localeCompare(a)
      );
      if (selectedArchiveYear !== 'all' && !years.includes(selectedArchiveYear)) {
        selectedArchiveYear = 'all';
      }
      els.archiveYearFilters.innerHTML = [
        `<button class="year-pill ${selectedArchiveYear === 'all' ? 'active' : ''}" data-year="all" type="button">すべて</button>`,
        ...years.map(
          (y) =>
            `<button class="year-pill ${selectedArchiveYear === y ? 'active' : ''}" data-year="${escapeHtml(y)}" type="button">${escapeHtml(y)}年</button>`
        ),
      ].join('');

      const filtered =
        selectedArchiveYear === 'all'
          ? limitedArchived
          : limitedArchived.filter((r) => getArchiveYearMonth(r).year === selectedArchiveYear);

      const groups = new Map();
      for (const r of filtered) {
        const ym = getArchiveYearMonth(r);
        if (!groups.has(ym.monthKey)) {
          groups.set(ym.monthKey, { label: ym.monthLabel, items: [] });
        }
        groups.get(ym.monthKey).items.push(r);
      }
      const sortedKeys = Array.from(groups.keys()).sort((a, b) => b.localeCompare(a));
      els.archiveLimitedGroups.innerHTML = sortedKeys
        .map((key) => {
          const g = groups.get(key);
          return `
            <div class="archive-month-group">
              <h3 class="archive-month-title">${escapeHtml(g.label)}</h3>
              <div class="archive-grid">
                ${g.items.map(renderArchiveCard).join('')}
              </div>
            </div>
          `;
        })
        .join('');
    } else {
      els.archiveLimitedSection.classList.add('hidden');
      els.archiveYearFilters.innerHTML = '';
      els.archiveLimitedGroups.innerHTML = '';
    }
  }

  function syncUiHeader() {
    els.archiveView.classList.toggle('hidden', !showingArchive);
    els.boardView.classList.toggle('hidden', showingArchive);
    renderTabsAndZones();

    const r = rankingsBySlug.get(currentMode);
    if (!r) {
      els.ruleText.textContent = '';
      els.archiveBanner.classList.add('hidden');
      return;
    }

    const iconPrefix = r.icon ? `${r.icon} ` : '';
    const desc = r.description || `${r.title}`;
    els.ruleText.textContent = `${iconPrefix}${r.title}：${desc}`;

    if (r.is_archived) {
      els.archiveBanner.classList.remove('hidden');
      const period = formatPeriod(r.starts_at, r.ends_at);
      const reasonText =
        r.effective_status === 'grace'
          ? '新規開始の受付は終了しました（終了前に開始したランの送信猶予中：終了後24時間まで送信可）。'
          : r.frozen_reason || 'このランキングは新規登録を終了しています。過去の記録・譜面詳細・.bplist DL を引き続き閲覧できます。';
      els.archiveBannerText.innerHTML = `
        <strong>受付終了（アーカイブ：閲覧・履歴・.bplist DL専用）</strong>
        <div>${escapeHtml(reasonText)}${period ? `（${escapeHtml(period)}）` : ''}</div>
      `;
    } else {
      els.archiveBanner.classList.add('hidden');
      els.archiveBannerText.innerHTML = '';
    }
  }

  async function fetchJson(path) {
    const res = await fetch(`${configuredApi}${path}`, { cache: 'no-store' });
    if (!res.ok) throw new Error(`HTTP ${res.status}`);
    return await res.json();
  }

  function renderLeaderboardLastSongReplayBadges(entry) {
    const rawSsId = String(entry?.last_song_ss_score_id ?? '').trim();
    const ssUrl =
      entry?.last_song_ss_replay_url ||
      (/^\d+$/.test(rawSsId) ? `https://watch.scoresaber.com/?scoreId=${rawSsId}` : '');
    const rawBlId = String(entry?.last_song_bl_score_id ?? '').trim();
    const blUrl =
      entry?.last_song_bl_replay_url ||
      (/^\d+$/.test(rawBlId) ? `https://replay.beatleader.com/?scoreId=${rawBlId}` : '');

    if (!ssUrl && !blUrl) {
      return '';
    }

    const songLabel = entry?.last_song_name ? `「${entry.last_song_name}」` : '最後の曲';
    const parts = [];
    if (ssUrl) {
      parts.push(
        `<a class="replay-badge replay-badge-ss" href="${escapeHtml(ssUrl)}" target="_blank" rel="noopener noreferrer" title="${escapeHtml(`ScoreSaber リプレイを見る（${songLabel}）`)}">▶SS</a>`
      );
    }
    if (blUrl) {
      parts.push(
        `<a class="replay-badge replay-badge-bl" href="${escapeHtml(blUrl)}" target="_blank" rel="noopener noreferrer" title="${escapeHtml(`BeatLeader リプレイを見る（${songLabel}）`)}">▶BL</a>`
      );
    }
    return `<span class="replay-badges board-replay-badges">${parts.join('')}</span>`;
  }

  function renderLeaderboard(entries) {
    els.statPlayers.textContent = String(entries.length);
    const maxCups = entries.reduce((m, e) => Math.max(m, Number(e.cleared_count) || 0), 0);
    els.statTopCups.textContent = String(maxCups);

    if (!entries.length) {
      els.body.innerHTML = '<tr><td colspan="7" class="empty-cell">まだこのモードの記録がありません。最初の挑戦者になろう！</td></tr>';
      return;
    }

    els.body.innerHTML = entries
      .map((entry) => {
        const rankCls = entry.rank <= 3 ? `rank-${entry.rank}` : 'rank-other';
        const avatarHtml = entry.avatar_url
          ? `<img class="avatar" src="${escapeHtml(entry.avatar_url)}" alt="" loading="lazy" />`
          : `<span class="avatar-placeholder">${escapeHtml((entry.display_name || '?').slice(0, 1).toUpperCase())}</span>`;
        const nameHtml = entry.profile_url
          ? `<a class="player-name" href="${escapeHtml(entry.profile_url)}" target="_blank" rel="noopener noreferrer">${escapeHtml(entry.display_name)}</a>`
          : `<span class="player-name">${escapeHtml(entry.display_name)}</span>`;
        const runCountText = Number(entry.run_count) > 1 ? `・全${entry.run_count}件` : '';

        return `
          <tr>
            <td><span class="rank-badge ${rankCls}">${entry.rank}</span></td>
            <td>
              <div class="player-cell">
                ${avatarHtml}
                <div class="player-name-wrap">
                  ${nameHtml}
                  <span class="player-meta">${escapeHtml(sourceLabel(entry.profile_source))}${escapeHtml(runCountText)}</span>
                </div>
              </div>
            </td>
            <td>
              <div class="cups-cell">
                <span class="cups-main">${Number(entry.cleared_count)}杯</span>
                ${formatEndReasonBadge(entry.end_reason, entry.mode, entry.cleared_count)}
                ${renderLeaderboardLastSongReplayBadges(entry)}
              </div>
            </td>
            <td class="score-cell">${Number(entry.total_score).toLocaleString('ja-JP')}</td>
            <td>${escapeHtml(formatDuration(entry.total_play_seconds))}</td>
            <td>${escapeHtml(formatDate(entry.played_at))}</td>
            <td>
              <div class="action-group">
                <button class="btn btn-sm btn-primary js-open-run" data-run-id="${entry.run_id}" type="button">譜面 / .bplist</button>
                <button class="btn btn-sm btn-secondary js-open-history" data-player-id="${escapeHtml(entry.player_id)}" data-player-name="${escapeHtml(entry.display_name)}" type="button">過去履歴</button>
              </div>
            </td>
          </tr>
        `;
      })
      .join('');
  }

  async function loadLeaderboard() {
    syncUiHeader();
    els.body.innerHTML = '<tr><td colspan="7" class="empty-cell">読み込み中...</td></tr>';

    if (!configuredApi) {
      setStatus('API URL が設定されていません。');
      els.body.innerHTML = '<tr><td colspan="7" class="empty-cell">データを読み込めませんでした。</td></tr>';
      return;
    }

    setStatus('');
    try {
      const data = await fetchJson(`/api/leaderboard?mode=${encodeURIComponent(currentMode)}&limit=100`);
      if (data.ranking && data.ranking.slug) {
        const existing = rankingsBySlug.get(data.ranking.slug);
        if (!existing) {
          rankingsBySlug.set(data.ranking.slug, data.ranking);
        }
      }
      renderLeaderboard(data.entries || []);
    } catch (err) {
      setStatus(`ランキングの取得に失敗しました（${err.message}）。`);
      els.body.innerHTML = '<tr><td colspan="7" class="empty-cell">データを読み込めませんでした。</td></tr>';
    }
  }

  async function initRankingsAndLoad() {
    if (!configuredApi) {
      setStatus('API URL が設定されていません。');
      els.body.innerHTML = '<tr><td colspan="7" class="empty-cell">データを読み込めませんでした。</td></tr>';
      return;
    }

    try {
      const data = await fetchJson('/api/rankings');
      allRankings = Array.isArray(data.rankings) ? data.rankings : [];
      rankingsBySlug.clear();
      for (const r of allRankings) {
        rankingsBySlug.set(r.slug, r);
      }
      if (!rankingsBySlug.has(currentMode)) {
        const firstPermanent = getPermanentActive()[0];
        if (firstPermanent) {
          currentMode = firstPermanent.slug;
        } else if (allRankings.length > 0) {
          currentMode = allRankings[0].slug;
        }
      }
    } catch (err) {
      setStatus(`ランキング一覧の取得に失敗しました（${err.message}）。`);
    }

    await loadLeaderboard();
  }

  function openModal(id) {
    document.getElementById(id).classList.remove('hidden');
  }

  function closeModal(id) {
    document.getElementById(id).classList.add('hidden');
  }

  function getSongReplayDisplayState(song, context = {}) {
    const ssUrl =
      song?.ss_replay_url ||
      (/^\d+$/.test(String(song?.ss_score_id || ''))
        ? `https://watch.scoresaber.com/?scoreId=${String(song.ss_score_id)}`
        : '');
    const blUrl =
      song?.bl_replay_url ||
      (/^\d+$/.test(String(song?.bl_score_id || ''))
        ? `https://replay.beatleader.com/?scoreId=${String(song.bl_score_id)}`
        : '');
    if (ssUrl || blUrl) {
      return { kind: 'badges', ssUrl, blUrl, label: '', title: '' };
    }

    const replaysSupported = context.replaysSupported !== false;
    const ssState = String(song?.ss_replay_state || 'pending');
    const blState = String(song?.bl_replay_state || 'pending');
    const isCleared = Number(song?.cleared) === 1;
    const attempts = Number(song?.replay_attempts) || 0;
    const ssIsPending = replaysSupported && ssState === 'pending' && attempts < REPLAY_MAX_ATTEMPTS;
    const blIsPending = replaysSupported && isCleared && blState === 'pending' && attempts < REPLAY_MAX_ATTEMPTS;
    const anyPending = ssIsPending || blIsPending;

    if (!replaysSupported) {
      return {
        kind: 'none',
        ssUrl: '',
        blUrl: '',
        label: 'リプレイ無し',
        title: 'リプレイ対象外（SteamID以外）またはリプレイはありません',
      };
    }

    if (context.resolving) {
      if (anyPending) {
        return {
          kind: 'loading',
          ssUrl: '',
          blUrl: '',
          label: 'リプレイ確認中…',
          title: 'ScoreSaber / BeatLeader のリプレイを確認しています',
        };
      }
      return {
        kind: 'none',
        ssUrl: '',
        blUrl: '',
        label: 'リプレイ無し',
        title: 'リプレイが見つかりませんでした',
      };
    }

    if (context.fetchFailed) {
      if (anyPending) {
        return {
          kind: 'error',
          ssUrl: '',
          blUrl: '',
          label: 'リプレイ取得失敗',
          title: 'リプレイ情報の取得に失敗しました。時間をおいて再度お試しください',
        };
      }
      return {
        kind: 'none',
        ssUrl: '',
        blUrl: '',
        label: 'リプレイ無し',
        title: 'リプレイが見つかりませんでした',
      };
    }

    if (context.inProgress) {
      if (anyPending) {
        return {
          kind: 'loading',
          ssUrl: '',
          blUrl: '',
          label: 'リプレイ確認中…',
          title: '現在リプレイを照会中です。しばらくしてから再度開いてください',
        };
      }
      return {
        kind: 'none',
        ssUrl: '',
        blUrl: '',
        label: 'リプレイ無し',
        title: 'リプレイが見つかりませんでした',
      };
    }

    if (context.degraded) {
      const ssFailed = typeof context.ssDegraded === 'boolean' ? context.ssDegraded : true;
      const blFailed = typeof context.blDegraded === 'boolean' ? context.blDegraded : true;
      if ((ssIsPending && ssFailed) || (blIsPending && blFailed)) {
        return {
          kind: 'error',
          ssUrl: '',
          blUrl: '',
          label: 'リプレイ取得失敗',
          title: '外部リプレイAPIからの取得に失敗しました。時間をおいて再度お試しください',
        };
      }
      if (anyPending) {
        return {
          kind: 'loading',
          ssUrl: '',
          blUrl: '',
          label: 'リプレイ確認中…',
          title: 'リプレイの反映待ち（再試行待ち）です',
        };
      }
      return {
        kind: 'none',
        ssUrl: '',
        blUrl: '',
        label: 'リプレイ無し',
        title: 'リプレイが見つかりませんでした',
      };
    }

    if (anyPending) {
      return {
        kind: 'loading',
        ssUrl: '',
        blUrl: '',
        label: 'リプレイ確認中…',
        title: 'リプレイの反映待ち（再試行待ち）です。しばらくしてから再度開いてください',
      };
    }

    return {
      kind: 'none',
      ssUrl: '',
      blUrl: '',
      label: 'リプレイ無し',
      title: 'ScoreSaber / BeatLeader にこのプレイのリプレイが見つかりませんでした',
    };
  }

  function renderReplayBadges(song, context = {}) {
    const state = getSongReplayDisplayState(song, context);
    if (state.kind === 'badges') {
      const parts = [];
      if (state.ssUrl) {
        parts.push(
          `<a class="replay-badge replay-badge-ss" href="${escapeHtml(state.ssUrl)}" target="_blank" rel="noopener noreferrer" title="ScoreSaber リプレイを見る">▶SS</a>`
        );
      }
      if (state.blUrl) {
        parts.push(
          `<a class="replay-badge replay-badge-bl" href="${escapeHtml(state.blUrl)}" target="_blank" rel="noopener noreferrer" title="BeatLeader リプレイを見る">▶BL</a>`
        );
      }
      return `<div class="replay-badges">${parts.join('')}</div>`;
    }
    if (state.kind === 'loading') {
      return `<span class="replay-status replay-status-loading" title="${escapeHtml(state.title)}">${escapeHtml(state.label)}</span>`;
    }
    if (state.kind === 'error') {
      return `<span class="replay-status replay-status-error" title="${escapeHtml(state.title)}">${escapeHtml(state.label)}</span>`;
    }
    return `<span class="replay-status replay-status-none" title="${escapeHtml(state.title)}">${escapeHtml(state.label)}</span>`;
  }

  function updateRunReplaySummaryStatus(context = {}, songs = []) {
    const existing = document.getElementById('run-replay-status');
    let cls = '';
    let text = '';

    if (context.resolving) {
      cls = 'replay-loading-hint';
      text = 'リプレイ確認中…';
    } else if (context.fetchFailed) {
      cls = 'replay-error-hint';
      text = '⚠ リプレイ情報の取得に失敗しました';
    } else if (context.degraded) {
      cls = 'replay-error-hint';
      text = '⚠ 一部リプレイ情報の取得に失敗しました';
    } else if (
      context.inProgress ||
      (Array.isArray(songs) && songs.some((s) => getSongReplayDisplayState(s, context).kind === 'loading'))
    ) {
      cls = 'replay-loading-hint';
      text = '一部リプレイは反映待ち（確認中）です';
    }

    if (!text) {
      if (existing) existing.remove();
      return;
    }

    if (existing) {
      existing.className = cls;
      existing.textContent = text;
      return;
    }

    const span = document.createElement('span');
    span.id = 'run-replay-status';
    span.className = cls;
    span.textContent = text;
    els.runSummaryBar.appendChild(span);
  }

  function updateRunModalReplays(songs, context = {}) {
    if (!Array.isArray(songs)) return;
    const byOrder = new Map();
    for (const s of songs) {
      byOrder.set(Number(s.song_order), s);
    }
    const cells = els.runSongsBody.querySelectorAll('.replay-cell[data-replay-order]');
    for (const cell of cells) {
      const order = Number(cell.dataset.replayOrder);
      const song = byOrder.get(order);
      if (song) {
        cell.innerHTML = renderReplayBadges(song, context);
      }
    }
  }

  async function openRunModal(runId) {
    const seq = ++activeRunModalSeq;
    openModal('run-modal');
    els.runSongsBody.innerHTML = '<tr><td colspan="8" class="empty-cell">読み込み中...</td></tr>';

    let run;
    let songs;
    let replaysNeedsResolve = false;
    let replaysSupported = true;
    try {
      const res = await fetchJson(`/api/runs/${encodeURIComponent(runId)}`);
      if (seq !== activeRunModalSeq) return;
      run = res.run;
      songs = res.songs || [];
      replaysNeedsResolve = Boolean(res.replays_needs_resolve);
      replaysSupported =
        typeof res.replays_supported === 'boolean'
          ? res.replays_supported
          : STEAM_ID64_REGEX.test(String(run?.player_id || '').trim());
    } catch (err) {
      if (seq !== activeRunModalSeq) return;
      els.runSongsBody.innerHTML = `<tr><td colspan="8" class="empty-cell">取得失敗：${escapeHtml(err.message)}</td></tr>`;
      return;
    }

    if (!run) {
      els.runSongsBody.innerHTML = '<tr><td colspan="8" class="empty-cell">ランが見つかりませんでした。</td></tr>';
      return;
    }

    const initialCtx = {
      replaysSupported,
      resolving: replaysNeedsResolve,
      fetchFailed: false,
      degraded: false,
      ssDegraded: false,
      blDegraded: false,
      inProgress: false,
    };

    activeRunForDownload = { run, songs };
    els.runModalTitle.textContent = `${run.display_name} — ${getRankingTitle(run.mode, run.mode_label)}`;
    els.runModalSub.textContent = `${formatDate(run.played_at)} ／ プレイ時間：${formatDuration(run.total_play_seconds)}`;
    els.runSummaryBar.innerHTML = `
      <span>クリア曲数：<strong>${Number(run.cleared_count)}杯</strong> ${formatEndReasonBadge(run.end_reason, run.mode, run.cleared_count)}</span>
      <span>合計スコア：<strong>${Number(run.total_score).toLocaleString('ja-JP')}</strong></span>
      <span>プレイ曲数（Fail含む）：<strong>${songs.length}曲</strong></span>
    `;
    updateRunReplaySummaryStatus(initialCtx, songs);

    els.runSongsBody.innerHTML = songs
      .map((s) => {
        const starText = Number(s.stars) > 0 ? `★${Number(s.stars).toFixed(2)}` : '-';
        const statusBadge = s.cleared
          ? '<span class="badge badge-clear">CLEAR</span>'
          : '<span class="badge badge-fail">FAIL</span>';
        return `
          <tr>
            <td>${Number(s.song_order)}</td>
            <td>${escapeHtml(s.song_name)}</td>
            <td>${escapeHtml(s.difficulty)}</td>
            <td>${escapeHtml(starText)}</td>
            <td class="score-cell">${Number(s.score).toLocaleString('ja-JP')}</td>
            <td>${Number(s.accuracy_percent).toFixed(1)}%</td>
            <td>${statusBadge}</td>
            <td class="replay-cell" data-replay-order="${Number(s.song_order)}">${renderReplayBadges(s, initialCtx)}</td>
          </tr>
        `;
      })
      .join('');

    if (replaysNeedsResolve) {
      try {
        const replayRes = await fetchJson(`/api/runs/${encodeURIComponent(runId)}/replays`);
        if (seq !== activeRunModalSeq) return;
        if (!replayRes || replayRes.ok === false || !Array.isArray(replayRes.songs)) {
          throw new Error('Invalid replay response');
        }
        const resolvedSongs = replayRes.songs;
        const resolvedCtx = {
          replaysSupported: replayRes.skipped_non_steam ? false : replaysSupported,
          resolving: false,
          fetchFailed: false,
          degraded: Boolean(replayRes.degraded),
          ssDegraded: typeof replayRes.ss_degraded === 'boolean' ? replayRes.ss_degraded : Boolean(replayRes.degraded),
          blDegraded: typeof replayRes.bl_degraded === 'boolean' ? replayRes.bl_degraded : Boolean(replayRes.degraded),
          inProgress: Boolean(replayRes.in_progress),
        };
        updateRunModalReplays(resolvedSongs, resolvedCtx);
        updateRunReplaySummaryStatus(resolvedCtx, resolvedSongs);
        if (activeRunForDownload && Number(activeRunForDownload.run?.id) === Number(runId)) {
          activeRunForDownload.songs = resolvedSongs;
        }
      } catch {
        if (seq !== activeRunModalSeq) return;
        const failedCtx = {
          replaysSupported,
          resolving: false,
          fetchFailed: true,
          degraded: true,
          ssDegraded: true,
          blDegraded: true,
          inProgress: false,
        };
        updateRunModalReplays(songs, failedCtx);
        updateRunReplaySummaryStatus(failedCtx, songs);
      }
    }
  }

  async function openPlayerHistory(playerId, playerName) {
    openModal('history-modal');
    els.historyModalTitle.textContent = `${playerName} の過去ラン履歴`;
    els.historyModalSub.textContent = `モード：${getRankingTitle(currentMode)}`;
    els.historyList.innerHTML = '<div class="empty-cell">読み込み中...</div>';

    let runs;
    try {
      const res = await fetchJson(`/api/players/${encodeURIComponent(playerId)}/runs?mode=${encodeURIComponent(currentMode)}&limit=50`);
      runs = res.runs || [];
    } catch (err) {
      els.historyList.innerHTML = `<div class="empty-cell">取得失敗：${escapeHtml(err.message)}</div>`;
      return;
    }

    if (!runs.length) {
      els.historyList.innerHTML = '<div class="empty-cell">保存された過去ランはありません。</div>';
      return;
    }

    els.historyList.innerHTML = runs
      .map((r, idx) => `
        <div class="history-item">
          <div>
            <div class="history-item-title">
              ${Number(r.cleared_count)}杯 / 合計 ${Number(r.total_score).toLocaleString('ja-JP')} pt
              ${idx === 0 ? '<span class="badge badge-complete">自己ベスト</span>' : ''}
              ${formatEndReasonBadge(r.end_reason, r.mode, r.cleared_count)}
            </div>
            <div class="history-item-meta">${escapeHtml(formatDate(r.played_at))} ／ 時間：${escapeHtml(formatDuration(r.total_play_seconds))}</div>
          </div>
          <button class="btn btn-sm btn-primary js-open-run" data-run-id="${r.run_id || r.id}" type="button">譜面詳細 / .bplist</button>
        </div>
      `)
      .join('');
  }

  function downloadActivePlaylist() {
    if (!activeRunForDownload || !configuredApi) return;
    const { run } = activeRunForDownload;
    window.location.href = `${configuredApi}/api/runs/${encodeURIComponent(run.id || run.run_id)}/playlist.bplist`;
  }

  els.btnDownloadBplist.addEventListener('click', downloadActivePlaylist);

  if (els.body) {
    els.body.addEventListener('click', (ev) => {
      if (ev.target && typeof ev.target.closest === 'function' && ev.target.closest('.replay-badge')) {
        ev.stopPropagation();
      }
    });
  }

  document.addEventListener('click', (ev) => {
    const closeTarget = ev.target.closest('[data-close-modal]');
    if (closeTarget) {
      closeModal(closeTarget.dataset.closeModal);
      return;
    }
    const archiveToggle = ev.target.closest('[data-action="toggle-archive"]');
    if (archiveToggle) {
      showingArchive = !showingArchive;
      syncUiHeader();
      return;
    }
    const yearBtn = ev.target.closest('[data-year]');
    if (yearBtn) {
      selectedArchiveYear = yearBtn.dataset.year;
      renderArchiveView(getArchivedRankings());
      return;
    }
    const modeTarget = ev.target.closest('[data-mode]');
    if (modeTarget) {
      currentMode = modeTarget.dataset.mode;
      showingArchive = false;
      updateUrlMode(currentMode);
      loadLeaderboard();
      return;
    }
    const runBtn = ev.target.closest('.js-open-run');
    if (runBtn) {
      closeModal('history-modal');
      openRunModal(runBtn.dataset.runId);
      return;
    }
    const histBtn = ev.target.closest('.js-open-history');
    if (histBtn) {
      openPlayerHistory(histBtn.dataset.playerId, histBtn.dataset.playerName);
    }
  });

  async function syncModVersionFromApi() {
    if (!configuredApi || !els.modVersionLabel) return;
    try {
      const data = await fetchJson('/api/health');
      const ver = typeof data?.version === 'string' ? data.version.trim().replace(/^v/i, '') : '';
      if (/^\d+\.\d+\.\d+([-.][0-9A-Za-z.]+)?$/.test(ver)) {
        els.modVersionLabel.textContent = `v${ver}`;
      }
    } catch {
      // Keep static HTML fallback version
    }
  }

  syncModVersionFromApi();
  initRankingsAndLoad();
})();
