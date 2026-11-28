// Plan catalogue shown in Subscription & Billing. Prices and features come from the design;
// the api / reports limits are placeholders: align them with the billing backend.
export const PLANS = [
  { id: 'starter', name: 'Starter', blurb: 'Try Urbanova with access for 14 days', price: 0, per: 'for 14 days', limits: { projects: 1, analyses: 1, members: 0, storageGb: 0, apiCalls: 100, reports: 5 },
    features: ['1 active projects', '1 analyses per month', '0 team member', 'Standard PDF reports', '0 GB secure storage'] },
  { id: 'individual', name: 'Individual', blurb: 'For independent consultants and focused project work.', price: 49, per: 'month', limits: { projects: 5, analyses: 30, members: 1, storageGb: 5, apiCalls: 1000, reports: 20 },
    features: ['5 active projects', '30 analyses per month', '1 team member', 'Standard PDF reports', '5 GB secure storage'] },
  { id: 'professional', name: 'Professional', blurb: 'For professional engineers and small consulting teams.', price: 149, per: 'month', limits: { projects: 20, analyses: 100, members: 5, storageGb: 10, apiCalls: 10000, reports: 50 },
    features: ['20 active projects', '100 analyses per month', '5 team members', 'Advanced branded reports', '10 GB secure storage'] },
  { id: 'business', name: 'Business', blurb: 'For growing firms managing multiple delivery teams.', price: 399, per: 'month', limits: { projects: Infinity, analyses: 500, members: 20, storageGb: 100, apiCalls: 100000, reports: 200 },
    features: ['Unlimited active projects', '500 analyses per month', '20 team members', 'API and SSO access', '100 GB secure storage'] },
];
export const planById = (id) => PLANS.find((p) => p.id === id) || PLANS[0];
