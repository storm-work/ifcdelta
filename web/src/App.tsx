import { Link, Route, Routes } from 'react-router'
import { DiffPage } from './pages/DiffPage'
import { ProjectPage } from './pages/ProjectPage'
import { ProjectsPage } from './pages/ProjectsPage'

export function App() {
  return (
    <>
      <header className="topbar">
        <Link to="/" className="brand">
          <img src="/favicon.svg" alt="" width={24} height={24} />
          IfcDelta
        </Link>
        <span className="tagline">git diff for building models</span>
        <a className="topbar-link" href="https://github.com/storm-work/IfcDelta" target="_blank" rel="noreferrer">
          GitHub
        </a>
      </header>
      <main className="container">
        <Routes>
          <Route path="/" element={<ProjectsPage />} />
          <Route path="/projects/:id" element={<ProjectPage />} />
          <Route path="/diffs/:id" element={<DiffPage />} />
          <Route
            path="*"
            element={
              <p>
                Page not found. <Link to="/">Back to projects</Link>
              </p>
            }
          />
        </Routes>
      </main>
    </>
  )
}
