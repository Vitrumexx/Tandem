using System;
using System.Collections.Concurrent;
using System.Threading;
using UnityEditor;
using UnityEngine;

namespace Tandem
{
    internal static class MainThread
    {
        sealed class Job
        {
            public Func<object> Work;
            public object Result;
            public Exception Error;
            public int State;
            public readonly ManualResetEventSlim Done = new ManualResetEventSlim(false);
        }

        static readonly ConcurrentQueue<Job> Jobs = new ConcurrentQueue<Job>();
        static readonly ConcurrentQueue<Action> Posts = new ConcurrentQueue<Action>();
        static int mainThreadId;

        public static void Initialize()
        {
            mainThreadId = Thread.CurrentThread.ManagedThreadId;
            EditorApplication.update -= Pump;
            EditorApplication.update += Pump;
        }

        public static bool IsMainThread
        {
            get { return Thread.CurrentThread.ManagedThreadId == mainThreadId; }
        }

        public static void Post(Action action)
        {
            Posts.Enqueue(action);
        }

        public static T Run<T>(Func<T> work, int timeoutMs)
        {
            if (IsMainThread) return work();
            var job = new Job { Work = () => work() };
            Jobs.Enqueue(job);
            if (!job.Done.Wait(timeoutMs))
            {
                if (Interlocked.CompareExchange(ref job.State, 2, 0) == 0)
                    throw new TimeoutException("Unity main thread did not respond in time");
                job.Done.Wait();
            }
            if (job.Error != null) throw job.Error;
            return (T)job.Result;
        }

        static void Pump()
        {
            int budget = 64;
            Action post;
            while (budget-- > 0 && Posts.TryDequeue(out post))
            {
                try { post(); }
                catch (Exception e) { Debug.LogException(e); }
            }
            budget = 64;
            Job job;
            while (budget-- > 0 && Jobs.TryDequeue(out job))
            {
                if (Interlocked.CompareExchange(ref job.State, 1, 0) != 0) continue;
                try { job.Result = job.Work(); }
                catch (Exception e) { job.Error = e; }
                finally { job.Done.Set(); }
            }
        }
    }
}
