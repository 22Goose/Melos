using System.Collections.Generic;
using AFMediaBar.Classes.Services.Credits;
using AFMediaBar.Classes.Services.Localization;
using AFMediaBar.Resources;

namespace AFMediaBar.ViewModels.Pages
{
    /// <summary>
    /// 设置窗口「感谢名单」页面的视图模型：承载实时公开名单状态、刷新动作及自愿署名草稿校验逻辑。
    /// View model for the "Supporters" page in Settings: manages live public roll state, refresh actions, and opt-in alias draft validation.
    /// </summary>
    public partial class ThanksViewModel : ObservableObject
    {
        private readonly SupporterRollService _rollService;
        private readonly LocalizationService? _localization;
        private SupporterRollSnapshot _snapshot;
        private bool _active;

        /// <summary>
        /// 创建感谢名单页视图模型。
        /// Creates the Supporters page view model.
        /// </summary>
        /// <param name="rollService">公开感谢名单同步服务。 / Public supporter roll synchronization service.</param>
        /// <param name="localization">界面语言服务，用于切换语言时更新状态提示与清空私信草稿。 / Interface localization service used to refresh status copy and reset the draft on language changes.</param>
        public ThanksViewModel(SupporterRollService rollService, LocalizationService? localization = null)
        {
            _rollService = rollService;
            _localization = localization;
            _snapshot = rollService.Current;
            ApplySnapshot(_snapshot);
            RefreshDraftState();
        }

        // Only the current page enters the visual tree, even with 2,000 supporters.
        internal const int PageSize = 12;
        private int _pageIndex;
        private IReadOnlyList<string> _matches = [];

        [ObservableProperty] private string _refreshHint = string.Empty;
        [ObservableProperty] private string _query = string.Empty;
        [ObservableProperty] private bool _canSearch;
        [ObservableProperty] private bool _hasQuery;
        [ObservableProperty] private bool _noMatches;
        [ObservableProperty] private bool _showPager;
        [ObservableProperty] private bool _hasPrevious;
        [ObservableProperty] private bool _hasNext;
        [ObservableProperty] private string _pageLabel = string.Empty;

        /// <summary>当前展示的公开署名列表。 / Public supporter aliases currently displayed.</summary>
        [ObservableProperty]
        private IReadOnlyList<string> _names = [];

        /// <summary>名单中是否至少有一位公开署名。 / Whether at least one public supporter alias is present.</summary>
        [ObservableProperty]
        private bool _hasNames;

        /// <summary>名单当前是否为空（用于展示温暖匿名致谢状态）。 / Whether the public roll is currently empty.</summary>
        [ObservableProperty]
        private bool _isEmpty = true;

        /// <summary>是否正在后台拉取最新名单。 / Whether a live roll refresh is currently in progress.</summary>
        [ObservableProperty]
        private bool _isRefreshing;

        /// <summary>刷新按钮当前是否可点击。 / Whether the manual refresh button is currently enabled.</summary>
        [ObservableProperty]
        private bool _canRefresh = true;

        /// <summary>安静展示在名单上方的实时同步状态行。 / Subtle inline sync status line shown above the supporter wall.</summary>
        [ObservableProperty]
        private string _syncStatusText = string.Empty;

        /// <summary>用户输入的自愿公开代号。 / User-entered optional public alias.</summary>
        [ObservableProperty]
        private string _aliasInput = string.Empty;

        /// <summary>用户是否已勾选公开展示同意框。 / Whether the user explicitly checked public display consent.</summary>
        [ObservableProperty]
        private bool _hasConsented;

        /// <summary>当前输入的代号是否符合规范。 / Whether the current alias satisfies all validation rules.</summary>
        [ObservableProperty]
        private bool _isAliasValid;

        /// <summary>是否应展示代号格式不合规范的提示。 / Whether to show the invalid-alias hint instead of the general rules.</summary>
        [ObservableProperty]
        private bool _showInvalidAlias;

        /// <summary>生成的私信草稿预览内容；未通过校验或未勾选同意时为空。 / Generated private message draft preview, or empty until valid and consented.</summary>
        [ObservableProperty]
        private string _draftPreview = string.Empty;

        /// <summary>当前是否存在可展示和复制的私信草稿。 / Whether a valid draft preview is ready to display and copy.</summary>
        [ObservableProperty]
        private bool _hasDraftPreview;

        /// <summary>复制私信按钮当前是否可用。 / Whether the copy-draft button is currently enabled.</summary>
        [ObservableProperty]
        private bool _canCopyDraft;

        /// <summary>底部私信发送状态提示的文案资源键。 / Localization resource key for the draft status hint.</summary>
        [ObservableProperty]
        private string _statusMessageKey = "Thanks.Send";

        /// <summary>当前显示的代号规则或错误提示文案。 / Active alias rule or validation error text.</summary>
        [ObservableProperty]
        private string _aliasRuleText = string.Empty;

        /// <summary>当前显示的私信发送或复制结果文案。 / Active draft send or clipboard copy status text.</summary>
        [ObservableProperty]
        private string _draftStatusText = string.Empty;

        /// <summary>最近一次快照更新回调（当视图层需要同步调度至 UI 线程时可注入）。 / Optional UI-thread marshaller supplied by the view when dispatching background snapshot updates.</summary>
        internal Action<Action>? MarshalToUi { get; set; }

        /// <summary>激活页面订阅并同步最新状态。 / Activates subscriptions and synchronizes current roll and copy state.</summary>
        public void Activate()
        {
            if (_active)
                return;

            _active = true;
            _rollService.SnapshotChanged += OnRollSnapshotChanged;
            if (_localization is not null)
                _localization.LanguageChanged += OnLanguageChanged;
            else
                Translations.LanguageChanged += OnLanguageChanged;

            ApplySnapshot(_rollService.Current);
            RefreshDraftState();
        }

        /// <summary>注销订阅并清空未发送的本地署名草稿。 / Unsubscribes listeners and clears any unsent local alias draft.</summary>
        public void Deactivate()
        {
            if (!_active)
                return;

            _active = false;
            _rollService.SnapshotChanged -= OnRollSnapshotChanged;
            if (_localization is not null)
                _localization.LanguageChanged -= OnLanguageChanged;
            else
                Translations.LanguageChanged -= OnLanguageChanged;

            ResetForm();
            ResetBrowse();
        }

        /// <summary>触发非阻塞的公开名单刷新。 / Triggers a non-blocking refresh of the public supporter roll.</summary>
        /// <param name="force">为 true 时跳过自动刷新冷却。 / True to bypass automatic refresh cooldown.</param>
        /// <param name="cancellationToken">页面生命周期取消令牌。 / Cancellation token tied to page lifetime.</param>
        public async Task RefreshAsync(bool force, CancellationToken cancellationToken)
        {
            try
            {
                var snapshot = await _rollService.RefreshAsync(force, cancellationToken).ConfigureAwait(false);
                DispatchUi(() => ApplySnapshot(snapshot));
            }
            catch (OperationCanceledException)
            {
                // Leaving the page or closing Settings cancels any pending refresh silently.
            }
        }

        /// <summary>清空代号输入、同意勾选与草稿预览。 / Resets the alias input, consent checkbox, and draft preview.</summary>
        public void ResetForm()
        {
            AliasInput = string.Empty;
            HasConsented = false;
            StatusMessageKey = "Thanks.Send";
            RefreshDraftState();
        }

        /// <summary>记录私信草稿复制成功。 / Marks the private message draft as copied.</summary>
        public void RecordCopySucceeded()
        {
            StatusMessageKey = "Thanks.Copied";
            DraftStatusText = Translations.Get(StatusMessageKey);
        }

        /// <summary>记录剪贴板写入失败。 / Marks the clipboard copy attempt as failed.</summary>
        public void RecordCopyFailed()
        {
            StatusMessageKey = "Diagnostics.CopyFailed";
            DraftStatusText = Translations.Get(StatusMessageKey);
        }

        /// <summary>按当前语言重新计算实时同步提示文案。 / Recomputes the sync status text in the active language.</summary>
        public void RefreshLocalizedText()
        {
            UpdateStatus();
            RefreshDraftState();
        }

        partial void OnAliasInputChanged(string value)
        {
            // Consent applies only to the exact alias shown in the preview.
            if (HasConsented)
                HasConsented = false;

            RefreshDraftState();
        }

        partial void OnHasConsentedChanged(bool value) => RefreshDraftState();

        private void OnRollSnapshotChanged(SupporterRollSnapshot snapshot) =>
            DispatchUi(() => ApplySnapshot(snapshot));

        private void OnLanguageChanged(object? sender, EventArgs e) =>
            DispatchUi(() =>
            {
                ResetForm();
                ResetBrowse();
                UpdateStatus();
            });

        private void ApplySnapshot(SupporterRollSnapshot snapshot)
        {
            bool namesChanged = !ReferenceEquals(_snapshot.Names, snapshot.Names) &&
                !_snapshot.Names.SequenceEqual(snapshot.Names, StringComparer.Ordinal);
            _snapshot = snapshot;
            IsEmpty = snapshot.Names.Count == 0;
            IsRefreshing = snapshot.IsRefreshing;
            CanRefresh = !snapshot.IsRefreshing;
            if (namesChanged || (Names.Count == 0 && !NoMatches))
                FilterNames();
            else
                UpdateStatus();
            if (namesChanged && !string.IsNullOrEmpty(AliasInput))
                UpdateAliasHint(SupporterRoll.Normalize(AliasInput));
        }

        partial void OnQueryChanged(string value)
        {
            _pageIndex = 0;
            FilterNames();
        }

        private void ResetBrowse()
        {
            _pageIndex = 0;
            if (Query.Length == 0) FilterNames();
            else Query = string.Empty;
        }

        private void FilterNames()
        {
            var all = _snapshot.Names;
            var term = Query.Trim();
            HasQuery = Query.Length != 0;
            CanSearch = all.Count > PageSize || HasQuery;
            if (term.Length > 0)
            {
                // Match the form used for stored aliases, including full-width Latin input.
                try { term = term.Normalize(System.Text.NormalizationForm.FormKC); }
                catch (ArgumentException) { /* A partial input-method sequence cannot match. */ }
            }
            _matches = term.Length == 0 ? all : all.Where(name =>
                name.Contains(term, StringComparison.OrdinalIgnoreCase)).ToArray();
            NoMatches = all.Count > 0 && _matches.Count == 0;
            DisplayPage(_pageIndex);
            UpdateStatus();
        }

        internal void NextPage() => DisplayPage(_pageIndex + 1);
        internal void PreviousPage() => DisplayPage(_pageIndex - 1);

        private void DisplayPage(int page)
        {
            int count = (_matches.Count + PageSize - 1) / PageSize;
            _pageIndex = Math.Clamp(page, 0, Math.Max(0, count - 1));
            Names = _matches.Count <= PageSize ? _matches :
                _matches.Skip(_pageIndex * PageSize).Take(PageSize).ToArray();
            HasNames = Names.Count > 0;
            ShowPager = count > 1;
            HasPrevious = _pageIndex > 0;
            HasNext = _pageIndex + 1 < count;
            PageLabel = ShowPager ? $"{_pageIndex + 1} / {count}" : string.Empty;
        }

        private void RefreshDraftState()
        {
            var raw = AliasInput ?? string.Empty;
            var normalized = SupporterRoll.Normalize(raw);
            bool valid = normalized is not null;
            bool consented = valid && HasConsented;
            var draft = SupporterRoll.Draft(normalized, consented, Translations.Get("Thanks.Template"));

            IsAliasValid = valid;
            ShowInvalidAlias = !valid && raw.Length > 0;
            UpdateAliasHint(normalized);
            DraftPreview = draft ?? string.Empty;
            HasDraftPreview = draft is not null;
            CanCopyDraft = draft is not null;
            StatusMessageKey = "Thanks.Send";
            DraftStatusText = Translations.Get(StatusMessageKey);
        }

        private void UpdateAliasHint(string? normalized)
        {
            // Use the whole roll, never just the current filtered page. The private
            // request is still available for a correction or an outdated cache.
            bool used = normalized is not null && _snapshot.Names.Contains(normalized, StringComparer.OrdinalIgnoreCase);
            AliasRuleText = Translations.Get(used ? "Thanks.AlreadyListed" :
                ShowInvalidAlias ? "Thanks.Invalid" : "Thanks.Rules");
        }

        private void UpdateStatus()
        {
            RefreshHint = Translations.Get(_snapshot.LastRefreshFailed ? "Thanks.Status.Offline" : "Thanks.Refresh");
            SyncStatusText = !string.IsNullOrWhiteSpace(Query) && _snapshot.Names.Count > 0
                ? Translations.Format("Thanks.Results", _matches.Count)
                : FormatSyncStatus(_snapshot);
        }

        internal static string FormatSyncStatus(SupporterRollSnapshot snapshot)
        {
            if (snapshot.IsRefreshing)
                return Translations.Get("Thanks.Status.Updating");

            int count = snapshot.Names.Count;
            if (snapshot.Source == SupporterRollSource.Live)
            {
                return count > 0
                    ? Translations.Format("Thanks.Status.SyncedCount", count)
                    : Translations.Get("Thanks.Status.SyncedEmpty");
            }

            return count > 0
                ? Translations.Format("Thanks.Status.CachedCount", count)
                : Translations.Get("Thanks.Status.CachedEmpty");
        }

        private void DispatchUi(Action action)
        {
            if (MarshalToUi is { } marshal)
                marshal(action);
            else
                action();
        }
    }
}
