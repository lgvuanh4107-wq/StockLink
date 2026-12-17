// StockLink — Dual-Metallic Workflow Notifications & Live Background Polling
(function () {
    'use strict';

    var POLL_INTERVAL_MS = 20000;
    var TOAST_AUTO_HIDE_MS = 7500;
    var MAX_STORED_IDS = 400;

    var CATEGORY_LABELS = {
        approval: 'Pending Approval',
        inbound: 'Inbound Shipment',
        task: 'Counting Task',
        update: 'Status Update',
        alert: 'Critical Alert'
    };

    var VALID_SEVERITIES = {
        champagne: true,
        info: true,
        success: true,
        danger: true
    };

    function getCategorySvg(category) {
        switch (category) {
            case 'approval':
                return '<svg width="16" height="16" viewBox="0 0 24 24" fill="none" aria-hidden="true">' +
                    '<path d="M9 12L11 14L15 10M12 3L4 6.5V12.09C4 16.92 7.41 21.35 12 22.5C16.59 21.35 20 16.92 20 12.09V6.5L12 3Z" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round"/>' +
                    '</svg>';
            case 'inbound':
                return '<svg width="16" height="16" viewBox="0 0 24 24" fill="none" aria-hidden="true">' +
                    '<path d="M16 3H1V16H16V3Z" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round"/>' +
                    '<path d="M16 8H20L23 11V16H16V8Z" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round"/>' +
                    '<circle cx="5.5" cy="18.5" r="2.5" stroke="currentColor" stroke-width="1.8"/>' +
                    '<circle cx="18.5" cy="18.5" r="2.5" stroke="currentColor" stroke-width="1.8"/>' +
                    '</svg>';
            case 'task':
                return '<svg width="16" height="16" viewBox="0 0 24 24" fill="none" aria-hidden="true">' +
                    '<path d="M9 5H7C5.89543 5 5 5.89543 5 7V19C5 20.1046 5.89543 21 7 21H17C18.1046 21 19 20.1046 19 19V7C19 5.89543 18.1046 5 17 5H15M9 5C9 6.10457 9.89543 7 11 7H13C14.1046 7 15 6.10457 15 5M9 5C9 3.89543 9.89543 3 11 3H13C14.1046 3 15 3.89543 15 5M9 14L11 16L15 12" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round"/>' +
                    '</svg>';
            case 'update':
                return '<svg width="16" height="16" viewBox="0 0 24 24" fill="none" aria-hidden="true">' +
                    '<path d="M9 12.75L11.25 15L15 9.75M21 12C21 16.9706 16.9706 21 12 21C7.02944 21 3 16.9706 3 12C3 7.02944 7.02944 3 12 3C16.9706 3 21 7.02944 21 12Z" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round"/>' +
                    '</svg>';
            case 'alert':
            default:
                return '<svg width="16" height="16" viewBox="0 0 24 24" fill="none" aria-hidden="true">' +
                    '<path d="M12 9V13M12 17H12.01M10.29 3.86L1.82 18C1.64537 18.3024 1.55296 18.6453 1.55199 18.9945C1.55101 19.3437 1.6415 19.6871 1.81442 19.9905C1.98735 20.2939 2.23672 20.5467 2.53771 20.7239C2.83869 20.901 3.18082 20.9962 3.53 21H20.47C20.8192 20.9962 21.1613 20.901 21.4623 20.7239C21.7633 20.5467 22.0127 20.2939 22.1856 19.9905C22.3585 19.6871 22.449 19.3437 22.448 18.9945C22.447 18.6453 22.3546 18.3024 22.18 18L13.71 3.86C13.5317 3.56611 13.2807 3.32312 12.9812 3.15448C12.6817 2.98585 12.3437 2.89725 12 2.89725C11.6563 2.89725 11.3183 2.98585 11.0188 3.15448C10.7193 3.32312 10.4683 3.56611 10.29 3.86Z" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round"/>' +
                    '</svg>';
        }
    }

    function formatTimestamp(raw) {
        if (!raw) {
            return '';
        }

        var parsed = new Date(raw);
        if (isNaN(parsed.getTime())) {
            return String(raw);
        }

        var diffSec = Math.floor((Date.now() - parsed.getTime()) / 1000);
        if (diffSec >= -30 && diffSec < 60) {
            return 'Just now';
        }
        if (diffSec >= 60 && diffSec < 3600) {
            return Math.floor(diffSec / 60) + 'm ago';
        }
        if (diffSec >= 3600 && diffSec < 86400) {
            return Math.floor(diffSec / 3600) + 'h ago';
        }

        var pad = function (n) { return n < 10 ? '0' + n : String(n); };
        return pad(parsed.getDate()) + '/' +
            pad(parsed.getMonth() + 1) + '/' +
            parsed.getFullYear() + ' ' +
            pad(parsed.getHours()) + ':' +
            pad(parsed.getMinutes());
    }

    function sanitizeRelativeUrl(url) {
        if (typeof url !== 'string') {
            return '/';
        }

        var trimmed = url.trim();
        if (trimmed.indexOf('/') === 0 && trimmed.indexOf('//') !== 0) {
            return trimmed;
        }

        return '/';
    }

    function loadIdSet(storage, key) {
        try {
            var raw = storage.getItem(key);
            if (!raw) {
                return null;
            }

            var arr = JSON.parse(raw);
            if (!Array.isArray(arr)) {
                return null;
            }

            return new Set(arr.filter(function (x) { return typeof x === 'string' && x.length > 0; }));
        } catch (err) {
            return null;
        }
    }

    function saveIdSet(storage, key, setObj) {
        try {
            var arr = Array.from(setObj);
            if (arr.length > MAX_STORED_IDS) {
                arr = arr.slice(arr.length - MAX_STORED_IDS);
            }
            storage.setItem(key, JSON.stringify(arr));
        } catch (err) {
            // Ignore storage quota or privacy-mode errors gracefully
        }
    }

    function initNotifications() {
        var dropdownEl = document.getElementById('slNotifDropdown');
        var btnEl = document.getElementById('slNotifBtn');
        var badgeEl = document.getElementById('slNotifBadge');
        var unreadPillEl = document.getElementById('slNotifUnreadPill');
        var markAllBtn = document.getElementById('slNotifMarkAllBtn');
        var listEl = document.getElementById('slNotifList');

        if (!dropdownEl || !btnEl || !badgeEl || !listEl) {
            return;
        }

        var toastEl = document.getElementById('slNotifToast');
        var toastIconEl = document.getElementById('slNotifToastIcon');
        var toastEyebrowEl = document.getElementById('slNotifToastEyebrow');
        var toastTitleEl = document.getElementById('slNotifToastTitle');
        var toastDescEl = document.getElementById('slNotifToastDesc');
        var toastViewEl = document.getElementById('slNotifToastView');
        var toastCloseEl = document.getElementById('slNotifToastClose');

        var rawUser = (dropdownEl.getAttribute('data-sl-user') || 'anonymous').trim().toLowerCase();
        var readStorageKey = 'sl_notif_read_' + rawUser;
        var seenSessionKey = 'sl_notif_seen_' + rawUser;

        var currentItems = [];
        var isFetching = false;
        var lastFetchAt = 0;
        var toastTimerId = null;
        var activeToastItemId = null;

        function getReadSet() {
            return loadIdSet(window.localStorage, readStorageKey) || new Set();
        }

        function markIdAsRead(id) {
            if (!id) {
                return;
            }

            var readSet = getReadSet();
            if (!readSet.has(id)) {
                readSet.add(id);
                saveIdSet(window.localStorage, readStorageKey, readSet);
            }
        }

        function triggerBellRing() {
            btnEl.classList.remove('is-ringing');
            // Force reflow so subsequent arrivals replay the keyframe cleanly
            void btnEl.offsetWidth;
            btnEl.classList.add('is-ringing');
        }

        function hideToast() {
            if (!toastEl) {
                return;
            }

            if (toastTimerId) {
                window.clearTimeout(toastTimerId);
                toastTimerId = null;
            }

            toastEl.classList.remove('is-visible');
            window.setTimeout(function () {
                if (!toastEl.classList.contains('is-visible')) {
                    toastEl.hidden = true;
                }
            }, 260);
        }

        function showToast(item, extraCount) {
            if (!toastEl || !item) {
                return;
            }

            if (toastTimerId) {
                window.clearTimeout(toastTimerId);
                toastTimerId = null;
            }

            activeToastItemId = item.id;
            var sev = VALID_SEVERITIES[item.severity] ? item.severity : 'champagne';
            var catLabel = CATEGORY_LABELS[item.category] || 'Workflow Notification';

            if (toastIconEl) {
                toastIconEl.className = 'sl-notif-toast-icon sl-notif-icon sl-sev-' + sev;
                toastIconEl.innerHTML = getCategorySvg(item.category);
            }

            if (toastEyebrowEl) {
                toastEyebrowEl.textContent = extraCount > 1
                    ? (catLabel + ' (+' + (extraCount - 1) + ' more)')
                    : ('New ' + catLabel);
            }

            if (toastTitleEl) {
                toastTitleEl.textContent = item.title || 'New workflow update';
            }

            if (toastDescEl) {
                toastDescEl.textContent = item.description || '';
            }

            if (toastViewEl) {
                toastViewEl.setAttribute('href', sanitizeRelativeUrl(item.url));
            }

            toastEl.hidden = false;
            void toastEl.offsetWidth;
            toastEl.classList.add('is-visible');

            toastTimerId = window.setTimeout(hideToast, TOAST_AUTO_HIDE_MS);
        }

        function renderEmptyState() {
            listEl.innerHTML =
                '<div class="sl-notif-empty">' +
                    '<div class="sl-notif-empty-icon" aria-hidden="true">' +
                        '<svg width="22" height="22" viewBox="0 0 24 24" fill="none">' +
                            '<path d="M9 12.75L11.25 15L15 9.75M21 12C21 16.9706 16.9706 21 12 21C7.02944 21 3 16.9706 3 12C3 7.02944 7.02944 3 12 3C16.9706 3 21 7.02944 21 12Z" stroke="currentColor" stroke-width="1.65" stroke-linecap="round" stroke-linejoin="round"/>' +
                        '</svg>' +
                    '</div>' +
                    '<div class="sl-notif-empty-text">All caught up — no pending actions</div>' +
                '</div>';
        }

        function renderNotifications(items) {
            var readSet = getReadSet();
            var unreadCount = 0;

            for (var i = 0; i < items.length; i++) {
                if (items[i] && items[i].id && !readSet.has(items[i].id)) {
                    unreadCount++;
                }
            }

            // Update badge counter (#slNotifBadge hidden when 0)
            if (unreadCount > 0) {
                badgeEl.textContent = unreadCount > 99 ? '99+' : String(unreadCount);
                badgeEl.classList.remove('d-none');
                badgeEl.hidden = false;
            } else {
                badgeEl.textContent = '0';
                badgeEl.classList.add('d-none');
                badgeEl.hidden = true;
            }

            if (unreadPillEl) {
                unreadPillEl.textContent = unreadCount + ' unread';
                unreadPillEl.classList.toggle('is-zero', unreadCount === 0);
            }

            if (markAllBtn) {
                markAllBtn.disabled = unreadCount === 0;
            }

            if (!items.length) {
                renderEmptyState();
                return;
            }

            var fragment = document.createDocumentFragment();

            items.forEach(function (item) {
                if (!item || !item.id) {
                    return;
                }

                var isUnread = !readSet.has(item.id);
                var sev = VALID_SEVERITIES[item.severity] ? item.severity : 'champagne';
                var safeUrl = sanitizeRelativeUrl(item.url);

                var link = document.createElement('a');
                link.className = 'sl-notif-item ' + (isUnread ? 'is-unread' : 'is-read') + ' is-sev-' + sev;
                link.href = safeUrl;
                link.setAttribute('data-notif-id', item.id);

                var iconWrap = document.createElement('div');
                iconWrap.className = 'sl-notif-icon sl-sev-' + sev;
                iconWrap.innerHTML = getCategorySvg(item.category);

                var content = document.createElement('div');
                content.className = 'sl-notif-content';

                var titleRow = document.createElement('div');
                titleRow.className = 'sl-notif-title-row';

                var titleEl = document.createElement('div');
                titleEl.className = 'sl-notif-item-title';
                titleEl.textContent = item.title || 'Notification';
                titleRow.appendChild(titleEl);

                if (isUnread) {
                    var dotEl = document.createElement('span');
                    dotEl.className = 'sl-notif-dot';
                    dotEl.setAttribute('title', 'Unread');
                    titleRow.appendChild(dotEl);
                }

                var descEl = document.createElement('div');
                descEl.className = 'sl-notif-item-desc';
                descEl.textContent = item.description || '';

                var metaRow = document.createElement('div');
                metaRow.className = 'sl-notif-meta';

                var catTag = document.createElement('span');
                catTag.className = 'sl-notif-cat-tag';
                catTag.textContent = CATEGORY_LABELS[item.category] || 'Update';

                var timeEl = document.createElement('span');
                timeEl.className = 'sl-notif-item-time';
                timeEl.textContent = formatTimestamp(item.timestamp);
                if (item.timestamp) {
                    timeEl.title = item.timestamp;
                }

                metaRow.appendChild(catTag);
                metaRow.appendChild(timeEl);

                content.appendChild(titleRow);
                content.appendChild(descEl);
                content.appendChild(metaRow);

                link.appendChild(iconWrap);
                link.appendChild(content);

                link.addEventListener('click', function () {
                    markIdAsRead(item.id);
                    renderNotifications(currentItems);
                });

                fragment.appendChild(link);
            });

            listEl.innerHTML = '';
            listEl.appendChild(fragment);
        }

        function processIncomingItems(items) {
            currentItems = Array.isArray(items) ? items : [];
            var readSet = getReadSet();
            var existingSeen = loadIdSet(window.sessionStorage, seenSessionKey);

            if (existingSeen === null) {
                // Initial fetch in this browser session: seed seen IDs without toast spam
                var initialSeen = new Set();
                currentItems.forEach(function (item) {
                    if (item && item.id) {
                        initialSeen.add(item.id);
                    }
                });
                saveIdSet(window.sessionStorage, seenSessionKey, initialSeen);
            } else {
                var newlyArrivedUnread = [];
                currentItems.forEach(function (item) {
                    if (!item || !item.id) {
                        return;
                    }
                    if (!existingSeen.has(item.id)) {
                        existingSeen.add(item.id);
                        if (!readSet.has(item.id)) {
                            newlyArrivedUnread.push(item);
                        }
                    }
                });

                saveIdSet(window.sessionStorage, seenSessionKey, existingSeen);

                if (newlyArrivedUnread.length > 0) {
                    triggerBellRing();
                    showToast(newlyArrivedUnread[0], newlyArrivedUnread.length);
                }
            }

            renderNotifications(currentItems);
        }

        function fetchNotifications() {
            if (isFetching) {
                return;
            }

            isFetching = true;
            lastFetchAt = Date.now();

            window.fetch('/api/notifications', {
                method: 'GET',
                credentials: 'same-origin',
                cache: 'no-store',
                headers: {
                    'Accept': 'application/json',
                    'X-Requested-With': 'XMLHttpRequest'
                }
            })
                .then(function (response) {
                    if (!response.ok) {
                        return null;
                    }
                    return response.json();
                })
                .then(function (payload) {
                    if (payload && Array.isArray(payload.items)) {
                        processIncomingItems(payload.items);
                    }
                })
                .catch(function () {
                    // Fail silently on transient network hiccups during background polling
                })
                .finally(function () {
                    isFetching = false;
                });
        }

        if (markAllBtn) {
            markAllBtn.addEventListener('click', function (e) {
                e.preventDefault();
                e.stopPropagation();

                var readSet = getReadSet();
                currentItems.forEach(function (item) {
                    if (item && item.id) {
                        readSet.add(item.id);
                    }
                });
                saveIdSet(window.localStorage, readStorageKey, readSet);
                renderNotifications(currentItems);
                hideToast();
            });
        }

        if (toastViewEl) {
            toastViewEl.addEventListener('click', function () {
                if (activeToastItemId) {
                    markIdAsRead(activeToastItemId);
                }
                hideToast();
            });
        }

        if (toastCloseEl) {
            toastCloseEl.addEventListener('click', function (e) {
                e.preventDefault();
                hideToast();
            });
        }

        // Immediate load on page open
        fetchNotifications();

        // Poll every 20,000 ms while tab is visible
        window.setInterval(function () {
            if (document.visibilityState === 'visible') {
                fetchNotifications();
            }
        }, POLL_INTERVAL_MS);

        // Refresh promptly when returning to a backgrounded tab if interval elapsed
        document.addEventListener('visibilitychange', function () {
            if (document.visibilityState === 'visible' && (Date.now() - lastFetchAt) >= POLL_INTERVAL_MS) {
                fetchNotifications();
            }
        });
    }

    if (document.readyState === 'loading') {
        document.addEventListener('DOMContentLoaded', initNotifications);
    } else {
        initNotifications();
    }
})();
