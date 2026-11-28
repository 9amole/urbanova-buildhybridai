import { useState, useEffect } from 'react';
import { notify } from '../../auth/store';
import { EMAIL } from '../../auth/forms';
import { Icon } from '../icons';
import { planById } from '../plans';
import { useSettings } from '../store';
import { api } from '../../api';
import { Avatar, Card, Confirm, Field, Modal, Popover } from '../ui';

// Backend OrganizationRole enum: Member = 0, Admin = 1, Owner = 2.
// System.Text.Json serializes enums as numbers, so requests/response values are mapped here.
const ORG_ROLE_VALUE = { Member: 0, Admin: 1, Owner: 2 };
const ORG_ROLE_NAME = ['Member', 'Admin', 'Owner'];
const INVITATION_STATUS_NAME = ['Pending', 'Accepted', 'Cancelled', 'Expired'];

const roleName = (role) => (typeof role === 'number' ? ORG_ROLE_NAME[role] || 'Member' : role || 'Member');
const roleValue = (role) => (typeof role === 'number' ? role : ORG_ROLE_VALUE[role] ?? 0);
const invitationStatus = (status) =>
  (typeof status === 'number' ? INVITATION_STATUS_NAME[status] || 'Pending' : status || 'Pending');
const nameFromEmail = (email) =>
  String(email || '').split('@')[0].replace(/[._-]+/g, ' ').replace(/\b\w/g, (c) => c.toUpperCase());

const ROLES = ['Admin', 'Member'];

const ROLE_DETAILS = {
  Admin: {
    label: 'Admin',
    icon: 'shieldcheck',
    desc: 'Can manage the workspace, invite members, and administer all projects.',
  },
  Member: {
    label: 'Member',
    icon: 'user',
    desc: 'Workspace member. Project roles decide whether they can view or edit each project.',
  },
};

export default function Team() {
  const S = useSettings();
  const { team: cachedTeam, plan, profile } = S;
  const cur = planById(plan.id);
  const total = cur.limits.members;

  const [team, setTeam] = useState(cachedTeam);
  const [q, setQ] = useState('');
  const [statusFilter, setStatusFilter] = useState('all');
  const [invite, setInvite] = useState(false);
  const [upsell, setUpsell] = useState(false);
  const [remove, setRemove] = useState(null);
  const [f, setF] = useState({ email: '', role: 'Member' });
  const [err, setErr] = useState('');
  const [loading, setLoading] = useState(false);

  const organizationId = profile?.companyId || null;

  useEffect(() => {
    if (organizationId) fetchMembersFromBackend();
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [organizationId]);

  async function fetchMembersFromBackend() {
    if (!organizationId) return;
    setLoading(true);
    try {
      const [membersResult, invitationsResult] = await Promise.all([
        api.request(`/api/organizations/${organizationId}/members`, { auth: true }),
        api.request(`/api/organizations/${organizationId}/invitations`, { auth: true }).catch(() => []),
      ]);

      const members = Array.isArray(membersResult) ? membersResult : membersResult?.members || [];
      const invitations = Array.isArray(invitationsResult)
        ? invitationsResult
        : invitationsResult?.invitations || [];

      const normalized = [
        ...members.map((m) => {
          const role = roleName(m.role);
          return {
            id: m.userId || m.id,
            name: m.displayName || nameFromEmail(m.email),
            email: m.email,
            role,
            status: 'Active',
            owner: role === 'Owner',
          };
        }),
        ...invitations.map((i) => ({
          id: i.id,
          name: nameFromEmail(i.inviteeEmail),
          email: i.inviteeEmail,
          role: roleName(i.role),
          status: invitationStatus(i.status),
          owner: false,
          invitation: true,
        })),
      ];

      setTeam(normalized);
    } catch (e) {
      // Keep the last known list on transient failures; never fake success.
      notify(e.detail || e.message || 'Could not load the team from the server.');
    } finally {
      setLoading(false);
    }
  }

  const active = team.filter((m) => m.status === 'Active');
  const pend = team.filter((m) => m.status === 'Pending');
  const used = team.filter((m) => !m.owner && m.status === 'Active').length;
  const available = total === Infinity ? Infinity : Math.max(total - used - pend.length, 0);

  const openInvite = () => {
    if (total === 0) return setUpsell(true);
    setF({ email: '', role: 'Member' });
    setErr('');
    setInvite(true);
  };

  const sendInvite = async (e) => {
    e.preventDefault();
    const email = f.email.trim().toLowerCase();
    if (!EMAIL.test(email)) return setErr('Enter a valid email address');
    if (team.some((m) => m.email.toLowerCase() === email)) return setErr('This person is already on your team');
    if (total !== Infinity && available < 1) return setErr('No seats left on your plan. Upgrade to invite more people.');
    if (!organizationId) return setErr('Your workspace is not linked to an organization yet. Reload the page and try again.');

    try {
      await api.request(`/api/organizations/${organizationId}/invitations`, {
        method: 'POST',
        auth: true,
        body: { email, role: roleValue(f.role) },
      });
      notify(`Invitation sent to ${email}`);
      setInvite(false);
      await fetchMembersFromBackend();
    } catch (e) {
      notify(e.detail || e.message || 'Failed to send invitation');
    }
  };

  const setRole = async (id, role) => {
    if (!organizationId) return;
    const member = team.find((m) => m.id === id);
    try {
      await api.request(`/api/organizations/${organizationId}/members/${id}/role`, {
        method: 'PUT',
        auth: true,
        body: { role: roleValue(role) },
      });
      notify(`Updated ${member?.name || 'member'}'s role to ${role}`);
      await fetchMembersFromBackend();
    } catch (e) {
      notify(e.detail || e.message || 'Failed to update role');
      // Re-read so the select shows the server's actual value.
      await fetchMembersFromBackend();
    }
  };

  const resendInvite = async (m) => {
    if (!organizationId) return;
    try {
      await api.request(`/api/organizations/${organizationId}/invitations/${m.id}/resend`, {
        method: 'POST',
        auth: true,
      });
      notify(`Invitation re-sent to ${m.email}`);
      await fetchMembersFromBackend();
    } catch (e) {
      notify(e.detail || e.message || 'Failed to re-send invitation');
    }
  };

  const confirmRemove = async () => {
    if (!organizationId || !remove) return;
    try {
      if (remove.status === 'Pending') {
        await api.request(`/api/organizations/${organizationId}/invitations/${remove.id}/revoke`, {
          method: 'POST',
          auth: true,
        });
        notify(`Invitation to ${remove.email} revoked`);
      } else {
        await api.request(`/api/organizations/${organizationId}/members/${remove.id}`, {
          method: 'DELETE',
          auth: true,
        });
        notify(`${remove.name} removed from workspace`);
      }
    } catch (e) {
      notify(e.detail || e.message || 'Failed to remove member');
    }
    setRemove(null);
    await fetchMembersFromBackend();
  };

  // --- Filtered shown members ---
  const shown = team.filter((m) => {
    const term = q.trim().toLowerCase();
    const matchesQ = !term || `${m.name} ${m.email} ${m.role}`.toLowerCase().includes(term);
    const matchesStatus = statusFilter === 'all' || m.status === statusFilter;
    return matchesQ && matchesStatus;
  });

  return (
    <div className="d-stack">
      {/* 1. Enhanced Workspace Capacity Stats */}
      <div className="d-team-stats">
        <div className="d-team-stat d-team-stat--seats">
          <div className="d-team-stat__ico"><Icon n="users" size={22} /></div>
          <div className="d-team-stat__body">
            <div className="d-team-stat__val">
              <b>{used} / {total === Infinity ? '∞' : total}</b>
              <span className="d-team-stat__pill">
                {available === Infinity ? 'Unlimited' : `${available} left`}
              </span>
            </div>
            <span className="d-team-stat__lbl">Workspace Seats Used</span>
          </div>
        </div>

        <div className="d-team-stat d-team-stat--active">
          <div className="d-team-stat__ico"><Icon n="checkcircle" size={22} /></div>
          <div className="d-team-stat__body">
            <div className="d-team-stat__val">
              <b>{active.length}</b>
              <span className="d-team-stat__pill d-team-stat__pill--green">Active</span>
            </div>
            <span className="d-team-stat__lbl">Active Members</span>
          </div>
        </div>

        <div className="d-team-stat d-team-stat--pending">
          <div className="d-team-stat__ico"><Icon n="mail" size={22} /></div>
          <div className="d-team-stat__body">
            <div className="d-team-stat__val">
              <b>{pend.length}</b>
              {pend.length > 0 && <span className="d-team-stat__pill d-team-stat__pill--amber">Awaiting</span>}
            </div>
            <span className="d-team-stat__lbl">Pending Invitations</span>
          </div>
        </div>
      </div>

      {/* 2. Main Team Members Management Card */}
      <Card className="d-flush">
        <div className="d-team-header">
          <div className="d-team-header__title">
            <div className="d-ico"><Icon n="users" size={22} /></div>
            <div>
              <div className="d-team-header__h2">
                <h2>Team Members</h2>
                <span className="d-count-badge">{team.length} {team.length === 1 ? 'member' : 'members'}</span>
              </div>
              <p>Manage workspace access, roles, and open invitations.</p>
            </div>
          </div>

          <div className="d-team-header__actions">
            <div className="d-team-search">
              <Icon n="search" size={16} />
              <input
                value={q}
                onChange={(e) => setQ(e.target.value)}
                placeholder="Search members..."
                aria-label="Search members"
              />
              {q && (
                <button type="button" className="d-search-clear" onClick={() => setQ('')} aria-label="Clear search">
                  <Icon n="x" size={14} />
                </button>
              )}
            </div>

            <button type="button" className="btn btn--navy d-btn d-btn--invite" onClick={openInvite}>
              <Icon n="plus" size={16} />
              <span>Invite Member</span>
            </button>
          </div>
        </div>

        {/* Status Filter Tabs Bar */}
        {team.length > 0 && (
          <div className="d-team-filters">
            <div className="d-team-tabs">
              <button
                type="button"
                className={'d-team-tab' + (statusFilter === 'all' ? ' is-active' : '')}
                onClick={() => setStatusFilter('all')}
              >All Members <span className="d-tab-count">{team.length}</span></button>
              <button
                type="button"
                className={'d-team-tab' + (statusFilter === 'Active' ? ' is-active' : '')}
                onClick={() => setStatusFilter('Active')}
              >Active <span className="d-tab-count">{active.length}</span></button>
              <button
                type="button"
                className={'d-team-tab' + (statusFilter === 'Pending' ? ' is-active' : '')}
                onClick={() => setStatusFilter('Pending')}
              >Pending <span className="d-tab-count">{pend.length}</span></button>
            </div>

            <div className="d-team-capacity">
              <span>Plan: <b>{cur.name}</b></span>
              <span className="d-sep">·</span>
              <span>{available === Infinity ? 'Unlimited' : `${available} seat${available === 1 ? '' : 's'}`} remaining</span>
            </div>
          </div>
        )}

        {/* Members Table */}
        <div className="d-tablewrap d-tablewrap--team">
          <table className="d-table d-table--team">
            <thead>
              <tr>
                <th style={{ width: '30%' }}>NAME</th>
                <th style={{ width: '30%' }}>EMAIL</th>
                <th style={{ width: '15%' }}>ROLE</th>
                <th style={{ width: '15%' }}>STATUS</th>
                <th style={{ width: '10%', minWidth: '70px' }} className="r">ACTIONS</th>
              </tr>
            </thead>
            <tbody>
              {loading && !shown.length ? (
                <tr>
                  <td colSpan="5">
                    <div className="d-team-empty">
                      <h4>Loading team members…</h4>
                    </div>
                  </td>
                </tr>
              ) : shown.length ? shown.map((m) => {
                const isYou = profile.email && m.email.toLowerCase() === profile.email.toLowerCase();
                return (
                  <tr key={m.id} className={m.status === 'Pending' ? 'is-pending' : ''}>
                    <td>
                      <div className="d-who">
                        <Avatar name={m.name} size={38} />
                        <div className="d-who__text">
                          <b>{m.name}</b>
                          <div className="d-who__badges">
                            {m.owner && (
                              <span className="d-tag d-tag--owner">
                                <Icon n="shieldcheck" size={12} /> Owner
                              </span>
                            )}
                            {isYou && !m.owner && <span className="d-tag d-tag--you">You</span>}
                          </div>
                        </div>
                      </div>
                    </td>
                    <td className="m">
                      <div className="d-email-cell">
                        <span>{m.email}</span>
                      </div>
                    </td>
                    <td>
                      {m.owner ? (
                        <div className="d-role-pill d-role-pill--owner" title="Workspace Owner has full Admin permissions">
                          <Icon n="shieldcheck" size={14} />
                          <span>Owner</span>
                        </div>
                      ) : m.status === 'Pending' ? (
                        <div className="d-role-pill" title="Role granted when the invitation is accepted">
                          <span>{m.role}</span>
                        </div>
                      ) : (
                        <div className="d-sel d-sel--role">
                          <select
                            aria-label={`Role for ${m.name}`}
                            value={m.role}
                            onChange={(e) => setRole(m.id, e.target.value)}
                          >
                            {ROLES.map((r) => <option key={r} value={r}>{r}</option>)}
                          </select>
                          <Icon n="chevdown" size={16} />
                        </div>
                      )}
                    </td>
                    <td>
                      {m.status === 'Active' ? (
                        <span className="d-status-pill d-status-pill--active">
                          <span className="d-dot d-dot--green" />Active
                        </span>
                      ) : (
                        <span className="d-status-pill d-status-pill--pending">
                          <span className="d-dot d-dot--amber" />Pending
                        </span>
                      )}
                    </td>
                    <td className="r">
                      {m.owner ? (
                        <span className="d-owner-shield" title="Workspace Owner">
                          <Icon n="shield" size={18} />
                        </span>
                      ) : (
                        <Popover
                          label={`Actions for ${m.name}`}
                          trigger={(p) => (
                            <button
                              type="button"
                              className="d-iconbtn d-iconbtn--b"
                              aria-label={p['aria-label']}
                              aria-haspopup="menu"
                              aria-expanded={p['aria-expanded']}
                              onClick={p.toggle}
                            >
                              <Icon n="more" />
                            </button>
                          )}>
                          {m.status === 'Pending' && (
                            <button type="button" role="menuitem" onClick={() => resendInvite(m)}>
                              <Icon n="mail" size={16} />
                              <span>Resend invitation</span>
                            </button>
                          )}
                          <button type="button" role="menuitem" className="danger" onClick={() => setRemove(m)}>
                            <Icon n="x" size={16} />
                            <span>{m.status === 'Pending' ? 'Revoke invitation' : 'Remove member'}</span>
                          </button>
                        </Popover>
                      )}
                    </td>
                  </tr>
                );
              }) : (
                <tr>
                  <td colSpan="5">
                    <div className="d-team-empty">
                      <div className="d-empty-icon"><Icon n="search" size={28} /></div>
                      <h4>No matching members found</h4>
                      <p>{q ? `No members matching "${q}".` : 'No team members in this filter category.'}</p>
                      {(q || statusFilter !== 'all') && (
                        <button
                          type="button"
                          className="btn d-btn d-btn--ghost"
                          onClick={() => { setQ(''); setStatusFilter('all'); }}>
                          Clear filters
                        </button>
                      )}
                    </div>
                  </td>
                </tr>
              )}
            </tbody>
          </table>
        </div>
      </Card>

      {/* 3. Enhanced Invite Modal */}
      <Modal open={invite} onClose={() => setInvite(false)} title="Invite a Team Member" wide>
        <form onSubmit={sendInvite} noValidate className="d-modal__form">
          <Field
            label="Work email address"
            error={err}
            id="invite-email"
            hint="They will receive an invitation email with a link to join your workspace."
          >
            <div className="d-inp-icon-wrap">
              <Icon n="mail" size={18} />
              <input
                id="invite-email"
                className="d-inp d-inp--icon"
                type="email"
                autoFocus
                value={f.email}
                onChange={(e) => { setF({ ...f, email: e.target.value }); setErr(''); }}
                placeholder="colleague@company.com"
              />
            </div>
          </Field>

          <div className="d-fld">
            <label>Select workspace role</label>
            <div className="d-role-cards">
              {ROLES.map((r) => {
                const det = ROLE_DETAILS[r];
                const selected = f.role === r;
                return (
                  <label key={r} className={'d-role-card' + (selected ? ' is-selected' : '')}>
                    <input
                      type="radio"
                      name="invite-role"
                      value={r}
                      checked={selected}
                      onChange={() => setF({ ...f, role: r })}
                    />
                    <div className="d-role-card__h">
                      <span className="d-role-card__ico"><Icon n={det.icon} size={18} /></span>
                      <b>{det.label}</b>
                    </div>
                    <p>{det.desc}</p>
                  </label>
                );
              })}
            </div>
          </div>

          <div className="d-invite-quota">
            <Icon n="users" size={18} />
            <span>
              <b>{available === Infinity ? 'Unlimited' : available}</b> seat{available === 1 ? '' : 's'} available on your <b>{cur.name}</b> plan.
            </span>
          </div>

          <div className="d-modal__f">
            <button type="button" className="btn d-btn d-btn--ghost" onClick={() => setInvite(false)}>Cancel</button>
            <button className="btn btn--navy d-btn">
              <Icon n="send" size={16} />
              <span>Send Invitation</span>
            </button>
          </div>
        </form>
      </Modal>

      {/* 4. Upsell Modal */}
      <Modal open={upsell} onClose={() => setUpsell(false)} title="Team seats not included">
        <p className="d-modal__p">The {cur.name} plan does not include team collaboration seats. Upgrade your subscription to invite colleagues.</p>
        <div className="d-modal__f">
          <button type="button" className="btn d-btn d-btn--ghost" onClick={() => setUpsell(false)}>Not now</button>
          <a className="btn btn--navy d-btn" href="#/settings/billing" onClick={() => setUpsell(false)}>View Plans & Pricing</a>
        </div>
      </Modal>

      {/* 5. Revoke / Remove Confirmation */}
      <Confirm
        open={!!remove}
        danger
        title={remove?.status === 'Pending' ? 'Revoke invitation?' : 'Remove team member?'}
        confirmLabel={remove?.status === 'Pending' ? 'Revoke invitation' : 'Remove member'}
        onClose={() => setRemove(null)}
        onConfirm={confirmRemove}
        text={remove ? `${remove.name} (${remove.email}) will ${remove.status === 'Pending' ? 'no longer be able to accept this workspace invite' : 'immediately lose access to this workspace and all projects'}.` : ''}
      />
    </div>
  );
}