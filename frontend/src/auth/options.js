// Dropdown values. The role / company / industry / location values are the ones the existing
// frontend already sent to POST /api/auth/register-with-company, so they stay unchanged.
export const ROLES = ['Site Engineer', 'Architect', 'Project Manager', 'Sustainability Specialist', 'Consultant', 'Developer', 'Other'];
export const COMPANY_TYPES = ['Consulting Office', 'Engineering Firm', 'Architecture Firm', 'Real Estate Developer', 'Urban Planning Firm', 'Sustainability Consulting', 'Other'];
export const COMPANY_SIZES = ['1-10', '11-50', '51-200', '200+'];
export const INDUSTRIES = ['Construction', 'Real Estate', 'Urban Planning', 'Environmental Services', 'Architecture', 'Other'];
export const LOCATIONS = ['Egypt', 'Saudi Arabia', 'United Arab Emirates', 'United Kingdom', 'United States', 'Other'];

// Phone country codes (the first one is the default)
export const COUNTRIES = [
  { name: 'Egypt', iso: 'EG', dial: '+20' }, { name: 'United Arab Emirates', iso: 'AE', dial: '+971' },
  { name: 'Saudi Arabia', iso: 'SA', dial: '+966' }, { name: 'Qatar', iso: 'QA', dial: '+974' },
  { name: 'Kuwait', iso: 'KW', dial: '+965' }, { name: 'Jordan', iso: 'JO', dial: '+962' },
  { name: 'United States', iso: 'US', dial: '+1' }, { name: 'United Kingdom', iso: 'GB', dial: '+44' },
];
