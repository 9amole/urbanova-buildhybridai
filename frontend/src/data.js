export const NAV = [
  { label: 'Home', href: '#top', spy: ['hero'] },
  { label: 'Features', href: '#features', spy: ['features'] },
  { label: 'Packages', href: '#experience', spy: ['experience'] },
  { label: 'About us', href: '#why', spy: ['why', 'testimonials'] },
  { label: 'Contact us', href: '#footer', spy: ['footer'] },
];
export const WHO = [
  { name: 'Urban Planners', img: 'who-1.jpg', filter: 'analysis' },
  { name: 'Consulting Offices', img: 'who-2.jpg', filter: 'reports' },
  { name: 'Real Estate Developers', img: 'who-3.jpg', filter: 'comparison' },
  { name: 'Engineering & Designers', img: 'who-1.jpg', filter: 'visualization' },
];
export const PROBLEMS = [
  'Disconnected Thermal Analysis & Cost Data',
  'Time Consuming CAD Iterations & Re Simulations',
  'Risk Of Exceeding Target Project Budgets',
  'Complex Technical Reports For Non Technical Clients',
];
export const FILTERS = [['all', 'All Features'], ['analysis', 'Analysis'], ['reports', 'Reports'], ['visualization', 'Visualization'], ['comparison', 'Comparison']];
export const FEATURES = [
  { id: 1, cat: 'analysis', img: 'feature-1.jpg', title: 'Environmental Analysis', text: 'Analyze heat, wind, and solar exposure directly on your design', chip: 'Core' },
  { id: 2, cat: 'comparison', img: 'feature-2.jpg', title: 'Scenario Comparison', text: 'Compare design alternatives side-by-side.', chip: 'Core' },
  { id: 3, cat: 'reports', img: 'feature-3.jpg', title: 'Reports', text: 'Generate client ready reports.', chip: 'Core' },
  { id: 4, cat: 'visualization', img: 'feature-1.jpg', title: '3D Visualization', text: 'Visualize your project in 3D', chip: 'Advanced' },
  { id: 5, cat: 'analysis', img: 'feature-2.jpg', title: 'Recommendations', text: 'Get evidence based recommendations with confidence levels.', chip: 'Core' },
  { id: 6, cat: 'comparison', img: 'feature-3.jpg', title: 'Cost & Impact', text: 'Compare environmental impact with implementation cost.', chip: 'Core' },
];
// Add more objects here and the testimonial arrows will cycle through them
export const QUOTES = [{
  name: 'Ahmed Hassan', role: 'Senior Site Engineer', img: 'testimonial.jpg',
  text: '" Urbanova helped us cut analysis time by 50% and make data driven decisions with confidence. The recommendations were clear, and the reports were client ready within minutes."',
  note: 'Completed 150+ projects with reliable environmental analysis and consistent data driven decisions.',
}];
export const FACES = [['team-1.jpg'], ['team-2.jpg'], ['team-3.jpg'], ['team-4.jpg']].map(([f]) => f);
export const EXPERIENCE = [['2D/3D', 'Visualization'], ['AI', 'Smarter Analysis'], ['COST', 'Real Impact']];
export const FOOTER_LINKS = [
  ['Product', [['Features', '#features'], ['Pricing', '#/settings/billing'], ['Demo']]],
  ['Company', [['About', '#why'], ['Team'], ['Careers'], ['Contact'], ['Partners']]],
  ['Navigation', [['Products'], ['Solutions'], ['Documentation'], ['Support']]],
];

export const SOCIAL_LINKS = [
  { key: 'linkedin', text: 'in', label: 'LinkedIn', href: 'https://www.linkedin.com/company/urbanova.eg/posts/' },
  { key: 'instagram', text: 'ig', label: 'Instagram', href: 'https://www.instagram.com/urbanova.eg' },
  { key: 'facebook', text: 'f', label: 'Facebook', href: 'https://www.facebook.com/urbanova.eg' },
  { key: 'x', text: 'X', label: 'X', href: 'https://x.com/Urbanova_eg' },
  { key: 'tiktok', text: 'tk', label: 'TikTok', href: 'https://www.tiktok.com/@urbanova.eg' },
];
