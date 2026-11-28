import { defineConfig } from 'vite';
import react from '@vitejs/plugin-react';

// base './' lets the build be copied into ASP.NET Core's wwwroot (or any sub-folder)
export default defineConfig({ plugins: [react()], base: './' });
