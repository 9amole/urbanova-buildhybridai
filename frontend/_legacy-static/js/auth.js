/**
 * Landing Page ↔ API integration: Create account / Log in dialogs and the
 * header's session state.
 *
 * Every action maps to an existing backend endpoint:
 *   Create account / Start Free Trial → POST /api/auth/register
 *   Log in                            → POST /api/auth/login
 *   Session restore                   → GET  /api/auth/me   (+ POST /api/auth/refresh on expiry)
 *   Log out                           → client-side session clear (the API has no revoke endpoint)
 *
 * All transport, error and session handling lives in js/api.js.
 */
(() => {
  const api = window.UrbanovaApi;
  const dlg = document.getElementById('authDlg');
  if (!api || !dlg) return;

  const $ = (s, r = document) => r.querySelector(s);
  const $$ = (s, r = document) => [...r.querySelectorAll(s)];

  // --- copy per entry point (values come from data-route on the Landing Page) --
  const INTENTS = {
    'create-account': {
      mode: 'register',
      kind: 'Create account',
      title: 'Create your Urbanova account',
      lead: 'Set up an account to analyze sites, compare design scenarios and share reports with your team.',
    },
    trial: {
      mode: 'register',
      kind: 'Free trial',
      title: 'Start your free trial',
      lead: 'Create your account and run your first site analysis right away.',
    },
    login: {
      mode: 'login',
      kind: 'Welcome back',
      title: 'Log in to Urbanova',
      lead: 'Sign in to continue with your projects, scenarios and reports.',
    },
  };

  // --- dialog parts ---------------------------------------------------------
  const forms = { register: $('#authRegister'), login: $('#authLogin') };
  const donePanel = $('[data-panel="done"]');
  const doneText = $('#authDoneText');
  const doneSwitch = $('[data-done-switch]');
  const status = $('#authStatus');
  const kind = $('#authKind');
  const title = $('#authTitle');
  const lead = $('#authLead');

  /** Field errors are keyed by the backend's ProblemDetails "errors" property names. */
  const FIELDS = {
    register: {
      displayname: { input: '#regName', error: '#regNameError' },
      email: { input: '#regEmail', error: '#regEmailError' },
      password: { input: '#regPassword', error: '#regPasswordError' },
    },
    login: {
      email: { input: '#loginEmail', error: '#loginEmailError' },
      password: { input: '#loginPassword', error: '#loginPasswordError' },
    },
  };

  // --- small helpers --------------------------------------------------------
  const setStatus = (text = '', mode = '') => {
    status.textContent = text;
    status.classList.toggle('is-error', mode === 'error');
    status.classList.toggle('is-busy', mode === 'busy');
  };

  const clearStatus = () => setStatus('');

  const setFieldError = (panel, field, message = '') => {
    const target = FIELDS[panel]?.[field];
    if (!target) return;
    $(target.error).textContent = message;
    const input = $(target.input);
    if (message) input.setAttribute('aria-invalid', 'true');
    else input.removeAttribute('aria-invalid');
  };

  const clearErrors = () => {
    Object.keys(FIELDS).forEach(panel =>
      Object.keys(FIELDS[panel]).forEach(field => setFieldError(panel, field)));
  };

  const resetMessages = () => { clearErrors(); clearStatus(); };

  const focusField = (panel, field) => $(FIELDS[panel][field].input).focus();

  // --- client-side pre-checks (mirror the API validators so obvious mistakes
  //     never burn a rate-limited request) ------------------------------------
  const EMAIL_MAX = 256;
  const PASSWORD_HELP = 'Use at least 8 characters, including an uppercase letter, a lowercase letter, a digit and a symbol.';

  const passwordProblem = value => {
    if (!value) return 'Password is required.';
    if (value.length > 100) return 'Password must be at most 100 characters.';
    if (value.length < 8) return 'Password must be at least 8 characters.';
    if (!/[A-Z]/.test(value) || !/[a-z]/.test(value) || !/[0-9]/.test(value) || !/[^A-Za-z0-9]/.test(value))
      return PASSWORD_HELP;
    return null;
  };

  const validateRegister = values => {
    let firstInvalid = null;
    if (values.displayName.length > 200) {
      setFieldError('register', 'displayname', 'Name must be at most 200 characters.');
      firstInvalid ??= 'displayname';
    }
    if (!values.email) {
      setFieldError('register', 'email', 'Email is required.');
      firstInvalid ??= 'email';
    } else if (values.email.length > EMAIL_MAX || !/^[^\s@]+@[^\s@]+\.[^\s@]+$/.test(values.email)) {
      setFieldError('register', 'email', 'Enter a valid email address.');
      firstInvalid ??= 'email';
    }
    const pw = passwordProblem(values.password);
    if (pw) {
      setFieldError('register', 'password', pw);
      firstInvalid ??= 'password';
    }
    if (firstInvalid) focusField('register', firstInvalid);
    return !firstInvalid;
  };

  const validateLogin = values => {
    let firstInvalid = null;
    if (!values.email) {
      setFieldError('login', 'email', 'Email is required.');
      firstInvalid = 'email';
    }
    if (!values.password) {
      setFieldError('login', 'password', 'Password is required.');
      firstInvalid ??= 'password';
    }
    if (firstInvalid) focusField('login', firstInvalid);
    return !firstInvalid;
  };

  /** Maps a ProblemDetails response to user-facing text. */
  const messageFor = err => {
    switch (err.code) {
      case 'INVALID_CREDENTIALS':
        return 'Invalid email or password.';
      case 'ACCOUNT_LOCKED':
        return err.detail || 'Too many failed attempts — this account is locked for 15 minutes.';
      case 'RATE_LIMITED':
        return 'Too many attempts from this browser for now. Please wait a minute and try again.';
      case 'NETWORK_ERROR':
        return err.detail;
      case 'EMAIL_TAKEN':
      case 'REGISTRATION_INVALID':
        return err.detail || 'The account could not be created.';
      default:
        if (err.status >= 500) {
          return `The Urbanova API reported a problem (HTTP ${err.status})${err.traceId ? ` — trace ${err.traceId}` : ''}. Please try again.`;
        }
        return err.detail || err.title || `Request failed (HTTP ${err.status}).`;
    }
  };

  // --- panels ---------------------------------------------------------------
  const setPanel = name => {
    Object.entries(forms).forEach(([key, form]) => { form.hidden = key !== name; });
    donePanel.hidden = name !== 'done';
  };

  function open(key = 'create-account', trigger = null) {
    const intent = INTENTS[key] || INTENTS['create-account'];
    lastTrigger = trigger || document.activeElement;
    // The feature dialog also carries "Start Free Trial" buttons: never stack dialogs.
    const featureDlg = document.getElementById('fdlg');
    if (featureDlg?.open) featureDlg.close();
    setPanel(intent.mode);
    kind.textContent = intent.kind;
    title.textContent = intent.title;
    lead.textContent = intent.lead;
    doneSwitch.hidden = true;
    resetMessages();
    if (!dlg.open) dlg.showModal();
    requestAnimationFrame(() => focusField(intent.mode, 'email'));
  }

  function showDone(text, { switchToLogin = false } = {}) {
    doneText.textContent = text;
    doneSwitch.hidden = !switchToLogin;
    resetMessages();
    setPanel('done');
    requestAnimationFrame(() => (switchToLogin ? doneSwitch : $('[data-auth-close]', donePanel)).focus());
  }

  /** Disables the submit button, shows progress, and routes failures to the UI. */
  async function busy(form, progress, work) {
    const submit = $('[data-auth-submit]', form);
    submit.disabled = true;
    form.setAttribute('aria-busy', 'true');
    setStatus(progress, 'busy');
    try {
      await work();
    } catch (err) {
      showError(form, err);
    } finally {
      submit.disabled = false;
      form.removeAttribute('aria-busy');
    }
  }

  function showError(form, err) {
    if (!(err instanceof api.ApiError)) {
      console.error(err);
      setStatus('Something went wrong. Please try again.', 'error');
      return;
    }

    const panel = form.dataset.panel;
    let shown = 0;
    Object.entries(err.fieldErrors).forEach(([field, messages]) => {
      const key = field.toLowerCase();
      if (!FIELDS[panel]?.[key] || !messages?.length) return;
      setFieldError(panel, key, messages[0]);
      if (!shown) focusField(panel, key);
      shown += 1;
    });

    setStatus(shown ? 'Please correct the highlighted fields.' : messageFor(err), 'error');
  }

  // --- form submissions -----------------------------------------------------
  forms.register.addEventListener('submit', async event => {
    event.preventDefault();
    const fields = forms.register.elements;
    const values = {
      email: fields.email.value.trim(),
      password: fields.password.value,
      displayName: fields.displayName.value.trim(),
    };
    resetMessages();
    if (!validateRegister(values)) return;

    await busy(forms.register, 'Creating your account…', async () => {
      const result = await api.register(values);
      if (result.signedIn) {
        showDone(`You are signed in as ${values.email}. Your Urbanova session is stored in this browser.`);
      } else {
        // 202: the API answers the same way for new and existing emails (VULN-002).
        showDone(result.message, { switchToLogin: true });
      }
    });
  });

  forms.login.addEventListener('submit', async event => {
    event.preventDefault();
    const fields = forms.login.elements;
    const values = {
      email: fields.email.value.trim(),
      password: fields.password.value,
    };
    resetMessages();
    if (!validateLogin(values)) return;

    await busy(forms.login, 'Signing you in…', async () => {
      const session = await api.login(values);
      showDone(`Signed in as ${session.email}. Welcome back.`);
    });
  });

  $$('[data-auth-show]').forEach(button =>
    button.addEventListener('click', () => open(button.dataset.authShow)));

  doneSwitch.addEventListener('click', () => open('login'));

  $$('[data-auth-close]').forEach(button => button.addEventListener('click', () => dlg.close()));

  dlg.addEventListener('click', event => { if (event.target === dlg) dlg.close(); });
  dlg.addEventListener('close', () => {
    setPanel('register');
    resetMessages();
    if (lastTrigger?.isConnected) lastTrigger.focus({ preventScroll: true });
  });

  // --- header session state -------------------------------------------------
  const headerBtns = $('.header__btns');
  const accountChip = $('#accountChip');
  const accountName = $('#accountName');
  const accountButtons = headerBtns ? $$(':scope > a', headerBtns) : [];
  const signOutButton = $('[data-auth-signout]');
  let lastTrigger = null;
  let restoring = false;

  function renderHeader() {
    const session = api.session;
    accountButtons.forEach(button => { button.hidden = !!session; });
    if (!accountChip) return;
    accountChip.hidden = !session;
    if (!session) return;
    const label = session.displayName || session.email || 'Signed in';
    accountName.textContent = label;
    accountName.title = session.email ? `Signed in as ${session.email}` : 'Signed in';
  }

  /** Confirms a restored session against GET /api/auth/me (refreshing the token if needed). */
  async function restoreSession() {
    renderHeader();
    const session = api.session;
    if (!session || restoring || session.displayName) return;
    restoring = true;
    try {
      await api.me();
      renderHeader();
    } catch (err) {
      // 401 → the stored pair is dead (api.js already cleared it); anything else
      // (network/500) means the API is unavailable, so the optimistic state stays.
      if (err instanceof api.ApiError && err.status === 401) api.signOut();
    } finally {
      restoring = false;
    }
  }

  if (signOutButton) {
    signOutButton.addEventListener('click', () => {
      api.signOut();
      setPanel('register');
      resetMessages();
    });
  }

  // Every session change (register/login/logout/refresh) re-renders the header and, with a
  // fresh session whose display name is still unknown, confirms it against GET /api/auth/me.
  api.onSessionChange(restoreSession);
  restoreSession();

  window.UrbanovaAuth = { open, close: () => dlg.close(), restore: restoreSession };
})();
