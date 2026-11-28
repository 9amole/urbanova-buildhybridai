import { useState } from 'react';
import { notify } from '../../auth/store';
import { Icon } from '../icons';
import { PLANS, planById } from '../plans';
import { addDays, fmtDate, saveSection, useSettings } from '../store';
import { Badge, Card, CardHead, Confirm, Field, Modal, UsageRow } from '../ui';

const luhn = (n) => { let s = 0; [...n].reverse().forEach((c, i) => { let d = +c; if (i % 2) { d *= 2; if (d > 9) d -= 9; } s += d; }); return s % 10 === 0; };

export const brandOf = (n) => {
  const digits = String(n || '').replace(/\D/g, '');
  if (/^4/.test(digits)) return 'Visa';
  if (/^(5[1-5]|2[2-7])/.test(digits)) return 'Mastercard';
  if (/^3[47]/.test(digits)) return 'Amex';
  if (/^(6011|65|64[4-9])/.test(digits)) return 'Discover';
  if (/^3(?:0[0-5]|[68])/.test(digits)) return 'Diners Club';
  if (/^(?:2131|1800|35)/.test(digits)) return 'JCB';
  return digits.length >= 2 ? 'Card' : '';
};

export const formatCardNumber = (val) => {
  const digits = String(val || '').replace(/\D/g, '');
  if (/^3[47]/.test(digits)) {
    const d = digits.slice(0, 15);
    const p1 = d.slice(0, 4);
    const p2 = d.slice(4, 10);
    const p3 = d.slice(10, 15);
    return [p1, p2, p3].filter(Boolean).join(' ');
  }
  const d = digits.slice(0, 19);
  const parts = d.match(/.{1,4}/g);
  return parts ? parts.join(' ') : d;
};

export const formatExpiry = (val, prevVal = '') => {
  if (prevVal && val.length < prevVal.length) {
    if (prevVal.endsWith('/') && !val.endsWith('/')) {
      return val.slice(0, -1);
    }
    return val;
  }
  const digits = String(val || '').replace(/\D/g, '').slice(0, 4);
  if (!digits) return '';
  if (digits.length === 1) {
    if (parseInt(digits, 10) > 1) return `0${digits}/`;
    return digits;
  }
  const monthNum = parseInt(digits.slice(0, 2), 10);
  const monthStr = monthNum > 12 ? '12' : digits.slice(0, 2);
  if (digits.length === 2) {
    return `${monthStr}/`;
  }
  return `${monthStr}/${digits.slice(2, 4)}`;
};

export const validateExpiry = (val) => {
  const clean = (val || '').trim();
  const m = /^(\d{1,2})\s*\/?\s*(\d{2}|\d{4})$/.exec(clean);
  if (!m) return { valid: false, error: 'Enter expiry as MM/YY' };
  const month = parseInt(m[1], 10);
  let year = parseInt(m[2], 10);
  if (year < 100) year += 2000;
  if (month < 1 || month > 12) return { valid: false, error: 'Enter a valid month (01–12)' };
  const endOfMonth = new Date(year, month, 0, 23, 59, 59);
  if (endOfMonth < new Date()) return { valid: false, error: 'Card has expired' };
  if (year > new Date().getFullYear() + 20) return { valid: false, error: 'Enter a valid expiry year' };
  return {
    valid: true,
    month,
    year,
    formattedShort: `${String(month).padStart(2, '0')}/${String(year).slice(-2)}`,
    formattedLong: `${String(month).padStart(2, '0')}/${year}`,
  };
};

const money = (n) => `$${Number(n).toFixed(2)}`;
const tone = { Paid: 'green', Pending: 'amber', Failed: 'red' };

function PaymentDialog({ open, onClose, onSaved, current }) {
  const [v, setV] = useState({ num: '', name: '', exp: '' }); const [err, setErr] = useState({}); const [busy, setBusy] = useState(false);
  const detectedBrand = brandOf(v.num);

  const submit = async (e) => {
    e.preventDefault(); const digits = v.num.replace(/\s/g, ''); const er = {};
    if (!/^\d{13,19}$/.test(digits) || !luhn(digits)) er.num = 'Enter a valid card number';
    if (v.name.trim().length < 2) er.name = 'Enter the name on the card';
    const expCheck = validateExpiry(v.exp);
    if (!expCheck.valid) er.exp = expCheck.error;
    setErr(er); if (Object.keys(er).length) return;
    setBusy(true);
    try {
      const finalBrand = detectedBrand && detectedBrand !== 'Card' ? detectedBrand : 'Card';
      await saveSection('payment', {
        brand: finalBrand,
        last4: digits.slice(-4),
        exp: expCheck.formattedLong,
        holderName: v.name.trim(),
      });
      notify('Payment method saved');
      setV({ num: '', name: '', exp: '' });
      onSaved?.();
      onClose();
    }
    catch (x) { setErr({ form: x.message }); } finally { setBusy(false); }
  };
  return (
    <Modal open={open} onClose={onClose} title={current ? 'Update payment method' : 'Add payment method'}>
      <form onSubmit={submit} noValidate className="d-modal__form">
        <Field label="Card number" error={err.num} id="cc-num">
          <div className="d-card-inp-wrap">
            <input
              id="cc-num"
              className="d-inp"
              inputMode="numeric"
              autoComplete="cc-number"
              placeholder="4242 4242 4242 4242"
              value={v.num}
              onChange={(e) => {
                const formatted = formatCardNumber(e.target.value);
                setV((prev) => ({ ...prev, num: formatted }));
                if (err.num) setErr((prev) => ({ ...prev, num: null }));
              }}
            />
            {detectedBrand && detectedBrand !== 'Card' && (
              <span className={`d-card-badge d-card-badge--${detectedBrand.toLowerCase().replace(/\s+/g, '')}`}>
                {detectedBrand}
              </span>
            )}
          </div>
        </Field>
        <div className="d-grid2">
          <Field label="Name on card" error={err.name} id="cc-name">
            <input
              id="cc-name"
              className="d-inp"
              autoComplete="cc-name"
              placeholder="e.g. John Doe"
              value={v.name}
              onChange={(e) => {
                setV((prev) => ({ ...prev, name: e.target.value }));
                if (err.name) setErr((prev) => ({ ...prev, name: null }));
              }}
            />
          </Field>
          <Field label="Expiry" error={err.exp} id="cc-exp">
            <input
              id="cc-exp"
              className="d-inp"
              autoComplete="cc-exp"
              placeholder="MM/YY"
              maxLength={5}
              value={v.exp}
              onChange={(e) => {
                const formatted = formatExpiry(e.target.value, v.exp);
                setV((prev) => ({ ...prev, exp: formatted }));
                if (err.exp) setErr((prev) => ({ ...prev, exp: null }));
              }}
            />
          </Field>
        </div>
        <p className="d-hint">Only the card brand, last 4 digits and expiry are kept. No payment is processed until the billing service is connected.</p>
        {err.form && <p className="d-err" role="alert">{err.form}</p>}
        <div className="d-modal__f"><button type="button" className="btn d-btn d-btn--ghost" onClick={onClose}>Cancel</button><button className="btn btn--navy d-btn" disabled={busy}>{busy ? 'Saving…' : 'Save card'}</button></div>
      </form>
    </Modal>
  );
}

export default function Billing() {
  const S = useSettings(); const { plan, payment, invoices, usage, team } = S;
  const cur = planById(plan.id); const trial = plan.status === 'trial'; const lim = cur.limits;
  const seatsUsed = team.filter((m) => !m.owner && m.status === 'Active').length;
  const endIso = trial ? plan.trialEndsAt : plan.nextPaymentAt;
  const plans = trial ? PLANS : PLANS.filter((p) => p.id !== 'starter');
  const [confirm, setConfirm] = useState(null); const [payOpen, setPayOpen] = useState(false); const [pending, setPending] = useState(null); const [busy, setBusy] = useState(false);
  const next = PLANS[PLANS.findIndex((p) => p.id === plan.id) + 1];

  const choose = (target) => { if (target.price > 0 && !payment) { setPending(target); setPayOpen(true); } else setConfirm({ type: 'switch', target }); };
  const doConfirm = async () => {
    setBusy(true);
    try {
      if (confirm.type === 'switch') {
        const target = confirm.target;
        const isPaid = target.price > 0;
        const now = new Date();
        const nextPayment = isPaid ? addDays(now.toISOString(), 30) : null;
        await saveSection('plan', {
          id: target.id,
          status: isPaid ? 'active' : 'trial',
          trialEndsAt: isPaid ? null : plan.trialEndsAt,
          nextPaymentAt: nextPayment,
          cancelAtPeriodEnd: false
        });
        if (isPaid) {
          const newInvoice = {
            id: `INV-${now.getFullYear()}-${Math.floor(1000 + Math.random() * 9000)}`,
            date: now.toISOString(),
            amount: target.price,
            status: 'Paid',
            planName: target.name,
            period: `${fmtDate(now.toISOString())} – ${fmtDate(nextPayment)}`,
          };
          await saveSection('invoices', (prev) => [newInvoice, ...(Array.isArray(prev) ? prev : [])]);
        }
        notify(`You are now on the ${target.name} plan`);
      }
      else if (confirm.type === 'cancel') {
        await saveSection('plan', { ...plan, cancelAtPeriodEnd: true });
        notify('Your subscription will end at the close of the billing period');
      }
      else {
        await saveSection('plan', { ...plan, cancelAtPeriodEnd: false });
        notify('Subscription resumed');
      }
      setConfirm(null);
    } catch (x) {
      notify(x.message || 'Could not update the subscription.');
    } finally {
      setBusy(false);
    }
  };
  const download = (inv) => {
    try {
      const text = [
        '============================================================',
        '                    URBANOVA INVOICE',
        '============================================================',
        `Invoice ID:       ${inv.id}`,
        `Date:             ${fmtDate(inv.date)}`,
        `Status:           ${(inv.status || 'Paid').toUpperCase()}`,
        `Plan:             ${inv.planName || cur.name}`,
        `Billing Period:   ${inv.period || 'Monthly'}`,
        `Amount Paid:      ${money(inv.amount)}`,
        '',
        '------------------------------------------------------------',
        'BILLED TO:',
        `Name:             ${S.profile.fullName || 'Workspace Customer'}`,
        `Email:            ${S.profile.email || ''}`,
        `Company:          ${S.profile.company || 'Urbanova Workspace'}`,
        `Payment Method:   ${payment ? `${payment.brand} ending in **** ${payment.last4}` : 'Credit Card'}`,
        '',
        '------------------------------------------------------------',
        'LINE ITEMS:',
        `Description:      Urbanova ${inv.planName || cur.name} Subscription`,
        `Amount:           ${money(inv.amount)}`,
        '------------------------------------------------------------',
        `TOTAL:            ${money(inv.amount)}`,
        '============================================================',
        'Thank you for using Urbanova.',
        'Support: support@urbanova.eg | https://urbanova.eg',
        '============================================================',
      ].join('\n');
      const blob = new Blob([text], { type: 'text/plain;charset=utf-8' });
      const url = URL.createObjectURL(blob);
      const a = document.createElement('a');
      a.href = url;
      a.download = `${inv.id}.txt`;
      document.body.appendChild(a);
      a.click();
      document.body.removeChild(a);
      URL.revokeObjectURL(url);
      notify(`Downloaded invoice ${inv.id}`);
    } catch {
      notify('Failed to download invoice receipt.');
    }
  };
  const dateLine = trial ? `Trial ends on ${fmtDate(plan.trialEndsAt)}` : plan.cancelAtPeriodEnd ? `Subscription ends on ${fmtDate(plan.nextPaymentAt)}` : `Next payment on ${fmtDate(plan.nextPaymentAt)}`;

  return (
    <div className="d-stack">
      <Card>
        <CardHead icon="checkcircle" big title="Current Plan" sub={trial ? "You are currently exploring Urbanova's features." : 'Your active subscription and monthly workspace allowances.'}
          right={plan.cancelAtPeriodEnd ? <b className="d-status d-status--amber">Cancels {fmtDate(plan.nextPaymentAt)}</b> : <b className="d-status">{trial ? 'Active (Trial)' : 'Active'}</b>} />
        <div className="d-plan">
          <div className="d-plan__l">
            <div className="d-plan__t"><h2>{trial && cur.id === 'starter' ? 'Free Trial' : cur.name}</h2><small>BILLED MONTHLY</small></div>
            <p>{trial ? 'For engineers who want to explore the full potential' : cur.blurb}</p>
            <div className="d-price"><b>${cur.price}</b><span> / month</span></div>
            <p className="d-date"><Icon n="calendar" size={18} />{dateLine}</p>
            <div className="d-plan__b">
              {trial ? <button type="button" className="btn btn--navy d-btn" onClick={() => choose(PLANS[2])}>Upgrade to Pro</button> : (<>
                <button type="button" className="btn btn--navy d-btn" disabled={!next} onClick={() => next && choose(next)}>Upgrade Plan</button>
                {plan.cancelAtPeriodEnd ? <button type="button" className="btn d-btn d-btn--ghost" onClick={() => setConfirm({ type: 'resume' })}>Resume Subscription</button>
                  : <button type="button" className="btn d-btn d-btn--danger" onClick={() => setConfirm({ type: 'cancel' })}>Cancel Subscription</button>}</>)}
            </div>
          </div>
          <div className="d-plan__r">
            <UsageRow label="Projects" value={usage.projects} max={lim.projects} />
            <UsageRow label="Analyses" value={usage.analyses} max={lim.analyses} />
            <UsageRow label="Team Members" value={seatsUsed} max={lim.members} />
          </div>
        </div>
      </Card>

      <div className="d-block">
        <CardHead icon="layers" title="Available Plans" sub="Choose the workspace capacity and collaboration level that fits your team" />
        <div className={'d-plans d-plans--' + plans.length}>
          {plans.map((p) => (
            <article key={p.id} className={'d-pcard' + (p.id === plan.id ? ' is-cur' : '')}>
              <div className="d-pcard__h"><h3>{p.name}</h3>{p.id === plan.id && <span className="d-chip">Current Plan</span>}</div>
              <p className="d-pcard__b">{p.blurb}</p>
              <div className="d-price d-price--s"><b>${p.price}</b><span> / {p.per}</span></div>
              <ul>{p.features.map((f) => <li key={f}><Icon n="checkcircle" size={16} />{f}</li>)}</ul>
              <button type="button" className={'btn d-btn ' + (p.id === plan.id ? 'd-btn--cur' : 'btn--navy')} disabled={p.id === plan.id} onClick={() => choose(p)}>{p.id === plan.id ? 'Current Plan' : 'Switch to This Plan'}</button>
            </article>
          ))}
        </div>
      </div>

      <Card className="d-flush">
        <div className="d-pad"><CardHead icon="receipt" title="Billing History" sub="Download invoices and review recent payment status." /></div>
        <div className="d-tablewrap"><table className="d-table">
          <thead><tr><th>INVOICE ID</th><th>DATE</th><th>AMOUNT</th><th>STATUS</th><th className="r">DOWNLOAD</th></tr></thead>
          <tbody>{invoices.length ? invoices.map((i) => (
            <tr key={i.id}><td><b>{i.id}</b></td><td className="m">{fmtDate(i.date)}</td><td>{money(i.amount)}</td><td><span className={'d-s d-s--' + (tone[i.status] || 'gray')}>{i.status}</span></td>
              <td className="r"><button type="button" className="d-iconbtn" aria-label={`Download ${i.id}`} onClick={() => download(i)}><Icon n="filedown" size={22} /></button></td></tr>
          )) : <tr><td colSpan="5" className="d-empty">Your invoices will appear here once you upgrade to a paid plan</td></tr>}</tbody>
        </table></div>
      </Card>

      <div className="d-grid2 d-cards">
        <Card>
          <CardHead icon="card" big title="Payment Method" sub="Card used for recurring subscription payments." />
          {payment ? (
            <div className="d-pay">
              <span className={`d-visa d-visa--${(payment.brand || 'card').toLowerCase().replace(/\s+/g, '')}`}>
                {(payment.brand || 'CARD').toUpperCase()}
              </span>
              <div>
                <b>{payment.brand} ending in **** {payment.last4}</b>
                <p>Expires {payment.exp} · Default method</p>
              </div>
            </div>
          )
            : (<div className="d-pay d-pay--e"><b>No payment method added</b><p>Add a card to upgrade your plan when your trial ends</p></div>)}
          <button type="button" className="btn btn--navy d-btn" onClick={() => { setPending(null); setPayOpen(true); }}>{payment ? 'Update Payment Method' : 'Add Payment Method'}</button>
        </Card>
        <Card>
          <CardHead icon="gauge" big title="Usage & Limits" sub={`Current billing period ends ${endIso ? fmtDate(addDays(endIso, -1)) : '—'}.`} />
          <div className="d-usages">
            <UsageRow label="Storage" value={usage.storageGb} max={lim.storageGb} text={`${usage.storageGb} GB / ${lim.storageGb} GB`} />
            <UsageRow label="API Calls" value={usage.apiCalls} max={lim.apiCalls} text={`${usage.apiCalls.toLocaleString('en-US')} / ${lim.apiCalls.toLocaleString('en-US')}`} />
            <UsageRow label="Reports Generated" value={usage.reports} max={lim.reports} />
          </div>
        </Card>
      </div>

      <PaymentDialog open={payOpen} current={!!payment} onClose={() => setPayOpen(false)} onSaved={() => { if (pending) setConfirm({ type: 'switch', target: pending }); setPending(null); }} />
      <Confirm open={!!confirm} busy={busy} onClose={() => setConfirm(null)} onConfirm={doConfirm} danger={confirm?.type === 'cancel'}
        title={confirm?.type === 'switch' ? `Switch to ${confirm.target.name}?` : confirm?.type === 'cancel' ? 'Cancel subscription?' : 'Resume subscription?'}
        confirmLabel={confirm?.type === 'switch' ? 'Confirm switch' : confirm?.type === 'cancel' ? 'Cancel subscription' : 'Resume'}
        text={confirm?.type === 'switch' ? `${confirm.target.name} costs $${confirm.target.price} / ${confirm.target.per}. Your allowances change immediately.` : confirm?.type === 'cancel' ? `Your plan stays active until ${fmtDate(plan.nextPaymentAt)}. After that you will lose paid features.` : 'Your subscription will renew as normal.'} />
    </div>
  );
}
