namespace OpenNFS.Server.Internal.V41
{
    using System;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V41.Generated;

    /// <summary>
    /// The client ID, session and stateid-management operations: EXCHANGE_ID, CREATE_SESSION, DESTROY_SESSION,
    /// DESTROY_CLIENTID, BIND_CONN_TO_SESSION, BACKCHANNEL_CTL, SET_SSV, TEST_STATEID, FREE_STATEID and
    /// RECLAIM_COMPLETE (RFC 8881 Sections 18.33 to 18.38, 18.47, 18.48, 18.50 and 18.51), and SEQUENCE out of
    /// position (18.46.3).
    /// </summary>
    internal sealed class Nfs41SessionOperations
    {
        private readonly Nfs41OperationServices _Services;

        internal Nfs41SessionOperations(Nfs41OperationServices services)
        {
            ArgumentNullException.ThrowIfNull(services);
            _Services = services;
        }

        internal nfs_resop4 Execute(nfs_opnum4 operation, nfs_argop4 arguments, Nfs41CompoundEnvironment environment)
        {
            ArgumentNullException.ThrowIfNull(arguments);
            ArgumentNullException.ThrowIfNull(environment);
            Nfs41StateManager state = _Services.State;
            Nfs41RequestContext request = environment.Request;
            switch (operation)
            {
                case nfs_opnum4.OP_EXCHANGE_ID:
                    if (arguments.opexchange_id is null)
                    {
                        return Nfs41ResultFactory.CreateStatus(operation, nfsstat4.NFS4ERR_BADXDR);
                    }

                    return new nfs_resop4
                    {
                        resop = operation,
                        opexchange_id = state.ExchangeId(arguments.opexchange_id, request.Principal),
                    };

                case nfs_opnum4.OP_CREATE_SESSION:
                    if (arguments.opcreate_session is null)
                    {
                        return Nfs41ResultFactory.CreateStatus(operation, nfsstat4.NFS4ERR_BADXDR);
                    }

                    CREATE_SESSION4res created = state.CreateSession(arguments.opcreate_session, request.Principal, request.ConnectionId);
                    if (created.csr_status == nfsstat4.NFS4_OK && created.csr_resok4?.csr_sessionid?.Value is byte[] createdId)
                    {
                        state.SetSessionMinorVersion(createdId, environment.MinorVersion);
                        _Services.Delegations.RequestRun();
                    }

                    return new nfs_resop4
                    {
                        resop = operation,
                        opcreate_session = created,
                    };

                case nfs_opnum4.OP_DESTROY_SESSION:
                    return DestroySession(arguments.opdestroy_session, environment);

                case nfs_opnum4.OP_DESTROY_CLIENTID:
                    if (arguments.opdestroy_clientid is null)
                    {
                        return Nfs41ResultFactory.CreateStatus(operation, nfsstat4.NFS4ERR_BADXDR);
                    }

                    return new nfs_resop4
                    {
                        resop = operation,
                        opdestroy_clientid = state.DestroyClientId(arguments.opdestroy_clientid, environment.Session),
                    };

                case nfs_opnum4.OP_BIND_CONN_TO_SESSION:
                    if (environment.Session is not null)
                    {
                        // RFC 8881 18.34.3: BIND_CONN_TO_SESSION MUST be the only operation in the COMPOUND.
                        return Nfs41ResultFactory.CreateStatus(operation, nfsstat4.NFS4ERR_NOT_ONLY_OP);
                    }

                    if (arguments.opbind_conn_to_session is null)
                    {
                        return Nfs41ResultFactory.CreateStatus(operation, nfsstat4.NFS4ERR_BADXDR);
                    }

                    BIND_CONN_TO_SESSION4res bound = state.BindConnection(arguments.opbind_conn_to_session, request.ConnectionId);
                    if (bound.bctsr_status == nfsstat4.NFS4_OK)
                    {
                        // A connection newly bound to the backchannel is probed before delegations rely on it.
                        _Services.Delegations.RequestRun();
                    }

                    return new nfs_resop4
                    {
                        resop = operation,
                        opbind_conn_to_session = bound,
                    };

                case nfs_opnum4.OP_BACKCHANNEL_CTL:
                    if (arguments.opbackchannel_ctl is null)
                    {
                        return Nfs41ResultFactory.CreateStatus(operation, nfsstat4.NFS4ERR_BADXDR);
                    }

                    BACKCHANNEL_CTL4res controlled = state.BackchannelControl(arguments.opbackchannel_ctl, environment.Session!);
                    if (controlled.bcr_status == nfsstat4.NFS4_OK)
                    {
                        _Services.Delegations.RequestRun();
                    }

                    return new nfs_resop4
                    {
                        resop = operation,
                        opbackchannel_ctl = controlled,
                    };

                case nfs_opnum4.OP_SEQUENCE:
                    // RFC 8881 18.46.3: SEQUENCE anywhere but first is NFS4ERR_SEQUENCE_POS.
                    return Nfs41ResultFactory.CreateStatus(operation, nfsstat4.NFS4ERR_SEQUENCE_POS);

                case nfs_opnum4.OP_SET_SSV:
                    // RFC 8881 18.47.3: SET_SSV on a client ID not created with SP4_SSV is NFS4ERR_INVAL,
                    // and this server only grants SP4_NONE.
                    return Nfs41ResultFactory.CreateStatus(operation, nfsstat4.NFS4ERR_INVAL);

                case nfs_opnum4.OP_TEST_STATEID:
                    return TestStateIds(arguments.optest_stateid, environment);

                case nfs_opnum4.OP_FREE_STATEID:
                    return FreeStateId(arguments.opfree_stateid, environment);

                default:
                    return Nfs41ResultFactory.CreateIllegal();
            }
        }

        private nfs_resop4 DestroySession(DESTROY_SESSION4args? arguments, Nfs41CompoundEnvironment environment)
        {
            if (arguments?.dsa_sessionid?.Value is null)
            {
                return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_DESTROY_SESSION, nfsstat4.NFS4ERR_BADXDR);
            }

            Nfs41SessionRecord? current = environment.Session;
            if (current is not null
                && current.SessionId.AsSpan().SequenceEqual(arguments.dsa_sessionid.Value)
                && !environment.IsLastOperation)
            {
                // RFC 8881 18.37.3: destroying the SEQUENCE session MUST be the final operation.
                return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_DESTROY_SESSION, nfsstat4.NFS4ERR_NOT_ONLY_OP);
            }

            return new nfs_resop4
            {
                resop = nfs_opnum4.OP_DESTROY_SESSION,
                opdestroy_session = _Services.State.DestroySession(arguments, environment.Request.ConnectionId),
            };
        }

        private nfs_resop4 TestStateIds(TEST_STATEID4args? arguments, Nfs41CompoundEnvironment environment)
        {
            if (arguments?.ts_stateids is null)
            {
                return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_TEST_STATEID, nfsstat4.NFS4ERR_BADXDR);
            }

            Nfs41ClientRecord client = environment.Client!;
            nfsstat4[] codes = new nfsstat4[arguments.ts_stateids.Length];
            for (int index = 0; index < codes.Length; index++)
            {
                codes[index] = _Services.State.TestStateId(client, arguments.ts_stateids[index]);
            }

            return new nfs_resop4
            {
                resop = nfs_opnum4.OP_TEST_STATEID,
                optest_stateid = new TEST_STATEID4res
                {
                    tsr_status = nfsstat4.NFS4_OK,
                    tsr_resok4 = new TEST_STATEID4resok { tsr_status_codes = codes },
                },
            };
        }

        private nfs_resop4 FreeStateId(FREE_STATEID4args? arguments, Nfs41CompoundEnvironment environment)
        {
            if (arguments?.fsa_stateid is null)
            {
                return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_FREE_STATEID, nfsstat4.NFS4ERR_BADXDR);
            }

            stateid4? effective = environment.ResolveStateIdArgument(arguments.fsa_stateid);
            nfsstat4 status = effective is null
                ? nfsstat4.NFS4ERR_BAD_STATEID
                : _Services.State.FreeStateId(environment.Client!, effective);
            return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_FREE_STATEID, status);
        }

        /// <summary>
        /// RECLAIM_COMPLETE (RFC 8881 18.51): the client has reclaimed everything it will reclaim. A second one is
        /// NFS4ERR_COMPLETE_ALREADY; the first also completes the client's reclaim in the shared state store, which ends
        /// the cluster grace period early once no client has reclaim records left (RFC 8881 8.4.2).
        /// </summary>
        internal async Task<nfs_resop4> ReclaimCompleteAsync(RECLAIM_COMPLETE4args? arguments, Nfs41CompoundEnvironment environment)
        {
            ArgumentNullException.ThrowIfNull(environment);
            if (arguments is null)
            {
                return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_RECLAIM_COMPLETE, nfsstat4.NFS4ERR_BADXDR);
            }

            if (arguments.rca_one_fs)
            {
                // RFC 8881 18.51.3: rca_one_fs applies to the current filehandle's file system; without
                // migration support there is nothing per file system to reclaim, so it is accepted and ignored.
                nfsstat4 handleStatus = environment.State.CurrentHandle is null ? nfsstat4.NFS4ERR_NOFILEHANDLE : nfsstat4.NFS4_OK;
                return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_RECLAIM_COMPLETE, handleStatus);
            }

            nfsstat4 status = _Services.State.ReclaimComplete(environment.Client!);
            if (status == nfsstat4.NFS4_OK)
            {
                await _Services.State.CompleteReclaimInStoreAsync(environment.Client!, environment.CancellationToken).ConfigureAwait(false);
            }

            return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_RECLAIM_COMPLETE, status);
        }
    }
}
